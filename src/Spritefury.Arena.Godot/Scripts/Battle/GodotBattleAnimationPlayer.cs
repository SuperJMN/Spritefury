using Godot;
using Spritefury.Arena.Game.Battle;
using Spritefury.Arena.Game.Packs;
using Spritefury.Arena.Godot.Audio;
using Spritefury.Arena.Godot.Rendering;
using SuppaBattle.Presentation;

namespace Spritefury.Arena.Godot.Battle;

/// <summary>
/// Interprets the engine's <see cref="AnimationStep"/> tree and manages persistent
/// <see cref="BattleVisualAttachment"/> visuals on a <see cref="BattleStage"/>.
/// </summary>
public sealed class GodotBattleAnimationPlayer : IDisposable
{
    private const int AttachmentLoopDelayMs = 16;

    private static readonly HashSet<PresentationFeature> SupportedFeatures =
    [
        PresentationFeature.Audio,
        PresentationFeature.Music,
        PresentationFeature.AnimatedSprites,
        PresentationFeature.Particles,
        PresentationFeature.CameraTransforms,
        PresentationFeature.ExpensiveEffects,
        PresentationFeature.GpuEffects,
    ];

    private readonly BattleStage stage;
    private readonly AudioHost audio;
    private readonly Dictionary<ActorNode, MountedActorSurface> mountedActorSurfaces = [];
    private readonly Dictionary<string, MountedVisualAttachment> mountedAttachments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ActorNode, ActorAnimationPauseState> actorPauseStates = [];
    private readonly AsyncLocal<ActorAnimationPauseScope?> currentPauseScope = new();
    private long nextPauseLeaseId;
    private bool disposed;

    public GodotBattleAnimationPlayer(BattleStage stage, AudioHost audio)
    {
        this.stage = stage;
        this.audio = audio;
        stage.Player.TransformChanged += PositionMountedAttachments;
        stage.Enemy.TransformChanged += PositionMountedAttachments;
    }

    public SortedDictionary<string, int> UnimplementedSteps { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Resolution of full-scene shader effects relative to the 800x450 scene. 1 draws them straight
    /// at screen resolution; lower values render into an offscreen target that is scaled up, which
    /// is what keeps heavy procedural shaders affordable on weak GPUs.
    /// </summary>
    public float ShaderScale { get; set; } = 1f;

    /// <summary>Playback speed multiplier (1x normal, 2x fast). Diagnostics always force 1x.</summary>
    public float SpeedMultiplier { get; set; } = 1f;

    public int ActiveShaderEffects { get; private set; }

    /// <summary>Last leaf steps started; used to attribute frame hitches.</summary>
    public Queue<string> RecentSteps { get; } = new();

    public Task Play(BattleVisualCue cue, CancellationToken cancellationToken = default)
    {
        return RunWithActorAnimationPauseScope(() => RunStep(cue.Root, cue, cancellationToken));
    }

    public void SetVisualAttachments(IReadOnlyList<BattleVisualAttachment> attachments)
    {
        var nextKeys = attachments.Select(AttachmentKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in mountedAttachments.Keys.Except(nextKeys, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            var mounted = mountedAttachments[key];
            StopAttachmentAnimation(mounted);
            mounted.Visual.QueueFree();
            mountedAttachments.Remove(key);
        }

        var animationsToStart = new List<MountedVisualAttachment>();
        foreach (var attachment in attachments)
        {
            var key = AttachmentKey(attachment);
            var targetLayer = LayerFor(attachment.Layer, attachment.Target);
            if (!mountedAttachments.TryGetValue(key, out var mounted))
            {
                var visual = CreateAttachmentVisual(attachment);
                targetLayer.AddChild(visual);
                mounted = new MountedVisualAttachment(attachment, visual, targetLayer);
                mountedAttachments[key] = mounted;
            }
            else if (RequiresAttachmentVisualReplacement(mounted.Attachment, attachment))
            {
                StopAttachmentAnimation(mounted);
                mounted.Visual.QueueFree();
                var visual = CreateAttachmentVisual(attachment);
                targetLayer.AddChild(visual);
                mounted = new MountedVisualAttachment(attachment, visual, targetLayer);
                mountedAttachments[key] = mounted;
            }
            else if (!ReferenceEquals(mounted.Layer, targetLayer))
            {
                mounted.Visual.Reparent(targetLayer, keepGlobalTransform: false);
                mounted.Layer = targetLayer;
            }

            mounted.Attachment = attachment;
            PositionAttachment(mounted.Visual, attachment);
            if (ShouldStartAttachmentAnimation(mounted))
            {
                animationsToStart.Add(mounted);
            }
        }

        foreach (var mounted in animationsToStart)
        {
            StartAttachmentAnimation(mounted);
        }
    }

    public void ClearVisualAttachments()
    {
        foreach (var mounted in mountedAttachments.Values)
        {
            StopAttachmentAnimation(mounted);
            mounted.Visual.QueueFree();
        }

        mountedAttachments.Clear();
    }

    public void ResetBattleVisuals()
    {
        ClearVisualAttachments();
        RemoveActorSurface(stage.Player);
        RemoveActorSurface(stage.Enemy);
        stage.Player.ResetVisual();
        stage.Enemy.ResetVisual();
        stage.CameraOffset = Vector2.Zero;
        stage.CameraZoom = 1f;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        stage.Player.TransformChanged -= PositionMountedAttachments;
        stage.Enemy.TransformChanged -= PositionMountedAttachments;
        ClearVisualAttachments();
        RemoveActorSurface(stage.Player);
        RemoveActorSurface(stage.Enemy);
    }

    private async Task RunWithActorAnimationPauseScope(Func<Task> run)
    {
        var leaseId = Interlocked.Increment(ref nextPauseLeaseId);
        var scope = new ActorAnimationPauseScope(leaseId);
        var previous = currentPauseScope.Value;
        currentPauseScope.Value = scope;
        try
        {
            await run();
        }
        finally
        {
            currentPauseScope.Value = previous;
            RestoreActorAnimationPauseScope(scope);
        }
    }

    private void SetActorAnimationPaused(ActorNode actor, bool isPaused)
    {
        var scope = currentPauseScope.Value;
        if (scope is null)
        {
            actor.AnimationPaused = isPaused;
            return;
        }

        if (isPaused)
        {
            if (scope.Acquire(actor))
            {
                AcquireActorAnimationPause(actor, scope.LeaseId);
            }
        }
        else if (scope.Release(actor))
        {
            ReleaseActorAnimationPause(actor, scope.LeaseId);
        }
        else
        {
            actor.AnimationPaused = false;
        }
    }

    private void AcquireActorAnimationPause(ActorNode actor, long leaseId)
    {
        if (!actorPauseStates.TryGetValue(actor, out var state))
        {
            state = new ActorAnimationPauseState(actor.AnimationPaused);
            actorPauseStates[actor] = state;
        }

        state.ActiveLeaseIds.Add(leaseId);
        actor.AnimationPaused = true;
    }

    private void ReleaseActorAnimationPause(ActorNode actor, long leaseId)
    {
        if (!actorPauseStates.TryGetValue(actor, out var state))
        {
            return;
        }

        state.ActiveLeaseIds.Remove(leaseId);
        if (state.ActiveLeaseIds.Count == 0)
        {
            actorPauseStates.Remove(actor);
            actor.AnimationPaused = state.OriginalPlaybackPaused;
        }
    }

    private void RestoreActorAnimationPauseScope(ActorAnimationPauseScope scope)
    {
        foreach (var actor in scope.Drain())
        {
            ReleaseActorAnimationPause(actor, scope.LeaseId);
        }
    }

    private async Task RunStep(AnimationStep step, BattleVisualCue cue, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (step is not (SequenceStep or ParallelStep or RepeatStep or FeatureGateStep or CalculationSwitchStep))
        {
            RecentSteps.Enqueue(step.GetType().Name);
            while (RecentSteps.Count > 4)
            {
                RecentSteps.Dequeue();
            }
        }

        switch (step)
        {
            case SequenceStep sequence:
                foreach (var child in sequence.Steps)
                {
                    await RunStep(child, cue, ct);
                }

                break;
            case ParallelStep parallel:
                await Task.WhenAll(parallel.Steps.Select(child => RunStep(child, cue, ct)).ToArray());
                break;
            case RepeatStep repeat:
                for (var i = 0; i < Math.Max(0, repeat.Count); i++)
                {
                    await RunStep(repeat.Step, cue, ct);
                }

                break;
            case FeatureGateStep gate:
                if (SupportedFeatures.Contains(gate.Feature))
                {
                    await RunStep(gate.Step, cue, ct);
                }
                else if (gate.Fallback is not null)
                {
                    await RunStep(gate.Fallback, cue, ct);
                }

                break;
            case CalculationSwitchStep calculationSwitch:
                if (calculationSwitch.SelectStep(cue.Calculations, cue.SubjectId, cue.TargetId, cue.SourceId) is { } selected)
                {
                    await RunStep(selected, cue, ct);
                }

                break;
            case SyncBattleEventStep sync:
                await Delay(sync.PauseMs, ct);
                break;
            case WaitStep wait:
                await Delay(wait.DurationMs, ct);
                break;
            case PlaySoundStep sound:
                await PlaySound(cue, sound.SoundId, sound.Pitch, sound.Volume, sound.DelayMs, ct);
                break;
            case PlayActorSoundStep sound:
                if (ArchetypeId(cue, sound.Actor) is { Length: > 0 } archetypeId)
                {
                    var soundId = sound.SoundId.Replace("{archetype}", archetypeId, StringComparison.OrdinalIgnoreCase);
                    await PlaySound(cue, soundId, sound.Pitch, sound.Volume, sound.DelayMs, ct);
                }

                break;
            case LungeActorStep lunge when TryActor(lunge.Actor, cue, out var actor):
                await MoveActor(actor, ForwardOffset(actor, cue, (float)lunge.Distance, 0f), lunge.DurationMs, lunge.Easing, ct);
                break;
            case ShiftActorStep shift when TryActor(shift.Actor, cue, out var actor):
                await MoveActor(actor, ForwardOffset(actor, cue, (float)shift.ForwardOffset, (float)shift.VerticalOffset), shift.DurationMs, shift.Easing, ct);
                break;
            case ReturnActorStep back when TryActor(back.Actor, cue, out var actor):
            {
                var start = actor.Offset;
                await Animate(back.DurationMs, back.Easing, p => actor.Offset = start.Lerp(Vector2.Zero, (float)p), ct);
                break;
            }
            case FadeActorStep fade when TryActor(fade.Actor, cue, out var actor):
            {
                var start = actor.Opacity;
                var end = Math.Clamp((float)fade.Opacity, 0f, 1f);
                await Animate(fade.DurationMs, fade.Easing, p => actor.Opacity = Mathf.Lerp(start, end, (float)p), ct);
                break;
            }
            case ScaleActorStep scale when TryActor(scale.Actor, cue, out var actor):
            {
                var start = actor.ActorScale;
                var end = new Vector2(
                    Math.Max(0.01f, (float)(scale.ScaleX ?? scale.Scale)),
                    Math.Max(0.01f, (float)(scale.ScaleY ?? scale.Scale)));
                await Animate(scale.DurationMs, scale.Easing, p => actor.ActorScale = start.Lerp(end, (float)p), ct);
                break;
            }
            case RotateActorStep rotate when TryActor(rotate.Actor, cue, out var actor):
            {
                var start = actor.ActorRotation;
                await Animate(rotate.DurationMs, rotate.Easing, p => actor.ActorRotation = Mathf.Lerp(start, (float)rotate.Degrees, (float)p), ct);
                break;
            }
            case BlinkActorStep blink when TryActor(blink.Actor, cue, out var actor):
            {
                var baseOpacity = actor.Opacity;
                var minimum = Math.Min(baseOpacity, Math.Clamp((float)blink.MinimumOpacity, 0f, 1f));
                var blinks = Math.Max(1, blink.Blinks);
                await Animate(blink.DurationMs, AnimationEasing.Linear, p =>
                {
                    var wave = (Math.Cos(p * blinks * 2d * Math.PI) + 1d) / 2d;
                    actor.Opacity = Mathf.Lerp(minimum, baseOpacity, (float)wave);
                }, ct);
                actor.Opacity = baseOpacity;
                break;
            }
            case ResetActorVisualStep reset when TryActor(reset.Actor, cue, out var actor):
                RemoveActorSurface(actor);
                actor.ResetVisual();
                break;
            case SetActorVisibilityStep visibility when TryActor(visibility.Actor, cue, out var actor):
                actor.Visible = visibility.IsVisible;
                if (visibility.Opacity is { } visibleOpacity)
                {
                    actor.Opacity = (float)visibleOpacity;
                }

                break;
            case SetActorAnimationPausedStep paused when TryActor(paused.Actor, cue, out var actor):
                SetActorAnimationPaused(actor, paused.IsPaused);
                break;
            case PrepareEntryPoseStep prepare when TryActor(prepare.Actor, cue, out var actor):
            {
                var forward = actor.IsPlayerSide ? 1f : -1f;
                RemoveActorSurface(actor);
                actor.BottomClipPixels = 0f;
                actor.Visible = true;
                actor.Opacity = (float)prepare.Opacity;
                var entryScale = Math.Max(0.01f, (float)prepare.Scale);
                actor.ActorScale = new Vector2(entryScale, entryScale);
                actor.Offset = new Vector2(-(float)prepare.BackOffset * forward, (float)prepare.VerticalOffset);
                break;
            }
            case BurrowActorStep burrow when TryActor(burrow.Actor, cue, out var actor):
                await RunBurrowActor(burrow, actor, cue, ct);
                break;
            case EmergeActorStep emerge when TryActor(emerge.Actor, cue, out var actor):
                await RunEmergeActor(emerge, actor, cue, ct);
                break;
            case ShakeActorStep shake when TryActor(shake.Target, cue, out var actor):
            {
                var baseOffset = actor.Offset;
                var oscillations = Math.Max(1, shake.Oscillations);
                await Animate(shake.DurationMs, AnimationEasing.Linear, p =>
                {
                    var wave = Math.Sin(p * Math.PI * 2d * oscillations);
                    actor.Offset = baseOffset + new Vector2((float)(wave * (double)shake.Amplitude), 0f);
                }, ct);
                actor.Offset = baseOffset;
                break;
            }
            case TintActorStep tint when TryActor(tint.Target, cue, out var actor):
            {
                var color = ParseColor(tint.Color);
                await Envelope(Math.Clamp((float)tint.Opacity, 0f, 1f), tint.FadeInMs, tint.DurationMs, tint.FadeOutMs, v => actor.SetTint(color, v), ct);
                break;
            }
            case FlashStep flash:
                await RunFlash(flash, cue, ct);
                break;
            case ShakeCameraStep shakeCamera:
                await Animate(shakeCamera.DurationMs, AnimationEasing.Linear, p =>
                {
                    stage.CameraOffset = new Vector2((float)(Math.Sin(p * Math.PI * 8d) * (double)shakeCamera.Magnitude), 0f);
                }, ct);
                stage.CameraOffset = Vector2.Zero;
                break;
            case ZoomCameraStep zoom:
            {
                var target = Math.Max(0.1f, (float)zoom.Scale);
                await Animate(zoom.DurationMs, AnimationEasing.CubicEaseOut, p => stage.CameraZoom = Mathf.Lerp(1f, target, (float)p), ct);
                await Animate(zoom.DurationMs, AnimationEasing.CubicEaseOut, p => stage.CameraZoom = Mathf.Lerp(target, 1f, (float)p), ct);
                stage.CameraZoom = 1f;
                break;
            }
            case ScreenTintStep screenTint:
            {
                var overlay = SceneRect(ParseColor(screenTint.Color));
                await WithNode(overlay, LayerFor(screenTint.Layer, screenTint.Target), () =>
                    Envelope(Math.Clamp((float)screenTint.Opacity, 0f, 1f), screenTint.FadeInMs, screenTint.HoldMs, screenTint.FadeOutMs, v => overlay.Modulate = new Color(1, 1, 1, v), ct));
                break;
            }
            case SpawnProjectileStep projectile:
                await RunProjectile(projectile, cue, ct);
                break;
            case ProjectileBarrageStep barrage:
                await RunProjectileBarrage(barrage, cue, ct);
                break;
            case ArcProjectileStep arcProjectile:
                await RunArcProjectile(arcProjectile, cue, ct);
                break;
            case ArcProjectileBarrageStep arcBarrage:
                await RunArcProjectileBarrage(arcBarrage, cue, ct);
                break;
            case ProjectileFlockStep flock:
                await RunProjectileFlock(flock, cue, ct);
                break;
            case ShowSpriteFrameStep spriteFrame:
                await RunAnchoredEffect(spriteFrame.SpriteKey, spriteFrame.Target, null, spriteFrame.DurationMs, 76f, cue, ct);
                break;
            case PlaySpriteAnimationStep spriteAnimation:
                await RunAnchoredEffect(
                    spriteAnimation.SpriteKey,
                    spriteAnimation.Target,
                    spriteAnimation.Layer,
                    Math.Max(1, spriteAnimation.FrameCount) * Math.Max(1, spriteAnimation.FrameDurationMs),
                    88f,
                    cue,
                    ct);
                break;
            case ConvergeSpritePairStep spritePair:
                await RunConvergeSpritePair(spritePair, cue, ct);
                break;
            case ShowTokenOverlayStep tokenOverlay:
                await RunAnchoredEffect(tokenOverlay.OverlayAssetId, tokenOverlay.Target, tokenOverlay.Layer, tokenOverlay.DurationMs, 92f, cue, ct);
                break;
            case EmitParticlesStep particles:
                await RunParticles(particles, cue, ct);
                break;
            case SparkleBurstStep sparkle:
                await RunSparkleBurst(sparkle, cue, ct);
                break;
            case RisingParticlesStep rising:
                await RunRisingParticles(rising, cue, ct);
                break;
            case FallingSpritesStep falling:
                await RunFallingSprites(falling, cue, ct);
                break;
            case OrbitSpritesStep orbit:
                await RunOrbitSprites(orbit, cue, ct);
                break;
            case BeamStep beam:
                await RunBeam(beam, cue, ct);
                break;
            case TrailStep trail:
                await RunTrail(trail, cue, ct);
                break;
            case ShaderEffectStep shaderEffect:
                await RunShaderEffect(shaderEffect, cue, ct);
                break;
            case LungeActorStep or ShiftActorStep or ReturnActorStep or FadeActorStep or ScaleActorStep or RotateActorStep
                or BlinkActorStep or ResetActorVisualStep or SetActorVisibilityStep or SetActorAnimationPausedStep
                or PrepareEntryPoseStep or BurrowActorStep or EmergeActorStep or ShakeActorStep or TintActorStep:
                // Actor step whose anchor does not resolve to an actor: nothing to do, same as the Avalonia host.
                break;
            default:
                var name = step.GetType().Name;
                UnimplementedSteps[name] = UnimplementedSteps.GetValueOrDefault(name) + 1;
                break;
        }
    }

    private async Task RunBurrowActor(BurrowActorStep step, ActorNode actor, BattleVisualCue cue, CancellationToken ct)
    {
        var descent = Math.Max(actor.BoxSize.Y, 32f);
        var startOffset = actor.Offset;
        var surface = EnsureActorSurface(
            actor,
            step.Actor,
            step.SurfaceAssetId,
            (float)step.SurfaceSizePixels,
            step.Layer,
            cue,
            startOffset,
            replaceOrigin: true);
        var endOffset = startOffset + new Vector2(0f, descent);

        actor.Visible = true;
        surface.Visual.Modulate = new Color(1, 1, 1, 0);
        surface.Visual.Scale = new Vector2(0.4f, 0.4f);

        await Animate(step.DurationMs, step.Easing, p =>
        {
            var t = (float)p;
            actor.Offset = new Vector2(startOffset.X, Mathf.Lerp(startOffset.Y, endOffset.Y, t));
            actor.BottomClipPixels = Mathf.Lerp(0f, descent, t);
            surface.Visual.Modulate = new Color(1, 1, 1, Math.Min(1f, t * 1.6f));
            var scale = Mathf.Lerp(0.4f, 1f, t);
            surface.Visual.Scale = new Vector2(scale, scale);
        }, ct);

        actor.Offset = endOffset;
        actor.BottomClipPixels = descent;
        actor.Visible = false;
    }

    private async Task RunEmergeActor(EmergeActorStep step, ActorNode actor, BattleVisualCue cue, CancellationToken ct)
    {
        var descent = Math.Max(actor.BoxSize.Y, 32f);
        var surface = EnsureActorSurface(
            actor,
            step.Actor,
            step.SurfaceAssetId,
            (float)step.SurfaceSizePixels,
            step.Layer,
            cue,
            actor.Offset,
            replaceOrigin: false);
        var originOffset = surface.OriginOffset;
        var hiddenOffset = originOffset + new Vector2(0f, descent);

        actor.Visible = true;
        actor.Offset = hiddenOffset;
        actor.BottomClipPixels = descent;
        surface.Visual.Modulate = Colors.White;
        surface.Visual.Scale = Vector2.One;

        await Animate(step.DurationMs, step.Easing, p =>
        {
            var t = (float)p;
            var remaining = 1f - t;
            actor.Offset = new Vector2(originOffset.X, Mathf.Lerp(hiddenOffset.Y, originOffset.Y, t));
            actor.BottomClipPixels = descent * remaining;
            var alpha = t < 0.5f ? 1f : Math.Max(0f, 1f - (t - 0.5f) * 2f);
            surface.Visual.Modulate = new Color(1, 1, 1, alpha);
        }, ct);

        actor.Offset = originOffset;
        actor.BottomClipPixels = 0f;
        RemoveActorSurface(actor);
    }

    private MountedActorSurface EnsureActorSurface(
        ActorNode actor,
        ActorAnchor anchor,
        string assetId,
        float size,
        string layer,
        BattleVisualCue cue,
        Vector2 originOffset,
        bool replaceOrigin)
    {
        var targetLayer = LayerFor(layer, anchor);
        if (mountedActorSurfaces.TryGetValue(actor, out var mounted))
        {
            if (!ReferenceEquals(mounted.Layer, targetLayer))
            {
                mounted.Visual.Reparent(targetLayer, keepGlobalTransform: false);
                mounted.Layer = targetLayer;
            }

            if (replaceOrigin)
            {
                mounted.OriginOffset = originOffset;
            }

            PositionActorSurface(actor, mounted.Visual, size, mounted.OriginOffset);
            return mounted;
        }

        var safeSize = Math.Max(1f, size);
        var visual = CreateEffectVisual(
            Asset(cue, assetId),
            safeSize,
            animated: false,
            height: Math.Max(1f, safeSize * 0.5f),
            fill: true);
        targetLayer.AddChild(visual);
        mounted = new MountedActorSurface(visual, targetLayer, originOffset);
        mountedActorSurfaces[actor] = mounted;
        PositionActorSurface(actor, visual, safeSize, mounted.OriginOffset);
        return mounted;
    }

    private static void PositionActorSurface(ActorNode actor, Node2D surface, float size, Vector2 originOffset)
    {
        var safeSize = Math.Max(1f, size);
        var surfaceHeight = Math.Max(1f, safeSize * 0.5f);
        if (surface is PackSprite sprite)
        {
            sprite.BoxSize = new Vector2(safeSize, surfaceHeight);
            sprite.QueueRedraw();
        }

        var centerX = actor.BaseCenter.X + originOffset.X;
        var centerY = actor.BaseCenter.Y + actor.BoxSize.Y * 0.4f + originOffset.Y;
        surface.Position = new Vector2(centerX, centerY);
    }

    /// <summary>Removes the mound a burrowed actor left on the ground.</summary>
    public void RemoveActorSurface(ActorNode actor)
    {
        if (!mountedActorSurfaces.Remove(actor, out var mounted))
        {
            return;
        }

        mounted.Visual.QueueFree();
    }

    private async Task RunFlash(FlashStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var color = ParseColor(step.Color);
        var peak = Math.Clamp((float)step.Opacity, 0f, 1f);
        var duration = Math.Max(0, step.DurationMs);
        if (TryActor(step.Target, cue, out var actor))
        {
            await Envelope(peak, duration / 2, 0, duration - duration / 2, v => actor.SetFlash(color, v), ct);
            return;
        }

        var overlay = SceneRect(color);
        await WithNode(overlay, LayerFor(null, step.Target), () =>
            Animate(duration, AnimationEasing.Linear, p =>
            {
                var envelope = p <= 0.5d ? p * 2d : Math.Max(0d, (1d - p) * 2d);
                overlay.Modulate = new Color(1, 1, 1, (float)envelope * peak);
            }, ct));
    }

    private async Task RunProjectile(SpawnProjectileStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var size = Math.Max(1f, (float)step.SizePixels);
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var visual = CreateEffectVisual(Asset(cue, step.SpriteKey), size, animated: false);
        visual.Position = origin;
        visual.Rotation = (destination - origin).LengthSquared() < 0.0001f ? 0f : (destination - origin).Angle();
        await WithNode(visual, LayerFor(null, step.Destination), () =>
            Animate(step.DurationMs, AnimationEasing.CubicEaseOut, p => visual.Position = origin.Lerp(destination, (float)p), ct));
    }

    private async Task RunProjectileBarrage(ProjectileBarrageStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var count = Math.Clamp(step.Count, 1, 48);
        var size = Math.Max(1f, (float)step.SizePixels);
        var height = Math.Max(1f, size * Math.Max(0.01f, (float)step.ParticleHeightRatio));
        var asset = string.IsNullOrWhiteSpace(step.ParticleAssetId) ? null : Asset(cue, step.ParticleAssetId);
        var shaderAsset = string.IsNullOrWhiteSpace(step.ParticleShaderAssetId) ? null : Asset(cue, step.ParticleShaderAssetId);
        var layer = LayerFor(step.Layer, step.Destination);
        var tasks = new List<Task>(count);
        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var angle = Mathf.Tau * index / count;
            var midpoint = (origin + destination) / 2f + Vector2.FromAngle(angle) * (float)step.Spread;
            var visual = CreateParticleVisual(asset, size, height, step.Color, shaderAsset, step.ParticleShaderUniforms, index);
            visual.Position = origin;
            tasks.Add(RunBarrageParticle(visual, origin, destination, midpoint, Math.Max(0, step.TravelDurationMs), step.Easing, layer, ct));
            if (index < count - 1 && step.StaggerDelayMs > 0)
            {
                await Delay(step.StaggerDelayMs, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunBarrageParticle(
        Node2D visual,
        Vector2 origin,
        Vector2 destination,
        Vector2 midpoint,
        int durationMs,
        AnimationEasing easing,
        Node2D layer,
        CancellationToken ct)
    {
        var shaderNode = visual as ShaderQuadNode;
        if (shaderNode is not null)
        {
            ActiveShaderEffects++;
        }

        try
        {
            await WithNode(visual, layer, () => Animate(durationMs, easing, p =>
            {
                var t = (float)p;
                visual.Position = QuadraticBezier(origin, midpoint, destination, t);
                var scale = 0.3f + Mathf.Sin(Mathf.Pi * t);
                visual.Scale = new Vector2(scale, scale);
                visual.Modulate = new Color(1, 1, 1, t < 0.1f ? t / 0.1f : t > 0.85f ? (1f - t) / 0.15f : 1f);
                shaderNode?.SetProgress(t);
            }, ct));
        }
        finally
        {
            if (shaderNode is not null)
            {
                ActiveShaderEffects--;
            }
        }
    }

    private Task RunArcProjectile(ArcProjectileStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var size = Math.Max(1f, (float)step.SizePixels);
        return RunArcParticle(
            Asset(cue, step.SpriteKey),
            origin,
            destination,
            size,
            size,
            Math.Max(0f, (float)step.ArcHeight),
            Math.Max(0, step.DurationMs),
            AnimationEasing.CubicEaseOut,
            step.RotateAlongTrajectory,
            (float)step.RotationOffsetDegrees,
            shaderAsset: null,
            shaderUniforms: null,
            particleIndex: 0,
            LayerFor(step.Layer, step.Destination),
            ct);
    }

    private async Task RunArcProjectileBarrage(ArcProjectileBarrageStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var count = Math.Clamp(step.Count, 1, 48);
        var launchInterval = count <= 1 ? 0 : Math.Max(0, step.LaunchWindowMs) / (count - 1);
        var direction = Normalize(destination - origin);
        var perpendicular = direction == Vector2.Zero ? new Vector2(1f, 0f) : new Vector2(-direction.Y, direction.X);
        var asset = Asset(cue, step.SpriteKey);
        var shaderAsset = string.IsNullOrWhiteSpace(step.ParticleShaderAssetId) ? null : Asset(cue, step.ParticleShaderAssetId);
        var layer = LayerFor(step.Layer, step.Destination);
        var size = Math.Max(1f, (float)step.SizePixels);
        var height = Math.Max(1f, size * Math.Max(0.01f, (float)step.ParticleHeightRatio));
        var seed = (double)step.Seed;
        var tasks = new List<Task>(count);

        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var spreadOffset = perpendicular * (CenteredNoise(index, seed) * (float)step.Spread);
            var arcHeight = Math.Max(0f, (float)step.ArcHeight) * (0.85f + Math.Abs(CenteredNoise(index + 13, seed)) * 0.3f);
            var rotationJitter = CenteredNoise(index + 29, seed) * (float)step.RotationJitterDegrees;
            tasks.Add(RunArcParticle(
                asset,
                origin + spreadOffset * 0.2f,
                destination + spreadOffset,
                size,
                height,
                arcHeight,
                Math.Max(0, step.TravelDurationMs),
                step.Easing,
                step.RotateAlongTrajectory,
                (float)step.RotationOffsetDegrees + rotationJitter,
                shaderAsset,
                step.ParticleShaderUniforms,
                index,
                layer,
                ct));

            if (index < count - 1 && launchInterval > 0)
            {
                await Delay(launchInterval, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunArcParticle(
        PackAssetReference? asset,
        Vector2 origin,
        Vector2 destination,
        float width,
        float height,
        float arcHeight,
        int durationMs,
        AnimationEasing easing,
        bool rotateAlongTrajectory,
        float rotationOffsetDegrees,
        PackAssetReference? shaderAsset,
        IReadOnlyDictionary<string, ShaderUniformValue>? shaderUniforms,
        int particleIndex,
        Node2D layer,
        CancellationToken ct)
    {
        var visual = CreateParticleVisual(asset, width, height, color: null, shaderAsset, shaderUniforms, particleIndex);
        visual.Position = origin;
        var shaderNode = visual as ShaderQuadNode;
        if (shaderNode is not null)
        {
            ActiveShaderEffects++;
        }

        try
        {
            await WithNode(visual, layer, () => Animate(durationMs, easing, p =>
            {
                var t = (float)p;
                visual.Position = ArcPoint(origin, destination, arcHeight, t);
                visual.Modulate = new Color(1, 1, 1, ProgressEnvelope(t));
                shaderNode?.SetProgress(t);
                if (rotateAlongTrajectory)
                {
                    var tangent = ArcTangent(origin, destination, arcHeight, t);
                    visual.RotationDegrees = VectorAngleDegrees(tangent) + rotationOffsetDegrees;
                }
            }, ct));
        }
        finally
        {
            if (shaderNode is not null)
            {
                ActiveShaderEffects--;
            }
        }
    }

    private async Task RunProjectileFlock(ProjectileFlockStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var count = Math.Clamp(step.Count, 1, 64);
        var launchInterval = count <= 1 ? 0 : Math.Max(0, step.LaunchWindowMs) / (count - 1);
        var direction = Normalize(destination - origin);
        var perpendicular = direction == Vector2.Zero ? new Vector2(1f, 0f) : new Vector2(-direction.Y, direction.X);
        var asset = Asset(cue, step.SpriteKey);
        var layer = LayerFor(step.Layer, step.Destination);
        var size = Math.Max(1f, (float)step.SizePixels);
        var seed = (double)step.Seed;
        var tasks = new List<Task>(count);

        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var endOffset = perpendicular * (CenteredNoise(index, seed) * (float)step.Spread);
            var startOffset = perpendicular * (CenteredNoise(index + 11, seed) * (float)step.Spread * 0.28f);
            var midpointOffset = perpendicular * (CenteredNoise(index + 23, seed) * (float)step.Spread * 0.75f);
            var midpoint = (origin + destination) / 2f + midpointOffset + new Vector2(0f, CenteredNoise(index + 31, seed) * 26f);
            var baseDuration = Math.Max(0, step.TravelDurationMs);
            var duration = baseDuration + (int)Math.Round(CenteredNoise(index + 41, seed) * baseDuration * 0.12d);
            var rotationJitter = CenteredNoise(index + 53, seed) * (float)step.RotationJitterDegrees;

            tasks.Add(RunFlockParticle(
                asset,
                origin + startOffset,
                destination + endOffset,
                midpoint,
                size,
                Math.Max(0, duration),
                step.Easing,
                step.RotateAlongTrajectory,
                (float)step.RotationOffsetDegrees + rotationJitter,
                layer,
                ct));

            if (index < count - 1 && launchInterval > 0)
            {
                await Delay(launchInterval, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunFlockParticle(
        PackAssetReference? asset,
        Vector2 origin,
        Vector2 destination,
        Vector2 midpoint,
        float size,
        int durationMs,
        AnimationEasing easing,
        bool rotateAlongTrajectory,
        float rotationOffsetDegrees,
        Node2D layer,
        CancellationToken ct)
    {
        var visual = CreateEffectVisual(asset, size, animated: false);
        visual.Position = origin;
        await WithNode(visual, layer, () => Animate(durationMs, easing, p =>
        {
            var t = (float)p;
            visual.Position = QuadraticBezier(origin, midpoint, destination, t);
            visual.Modulate = new Color(1, 1, 1, ProgressEnvelope(t));
            if (rotateAlongTrajectory)
            {
                var tangent = QuadraticBezierTangent(origin, midpoint, destination, t);
                visual.RotationDegrees = VectorAngleDegrees(tangent) + rotationOffsetDegrees;
            }
        }, ct));
    }

    private async Task RunConvergeSpritePair(ConvergeSpritePairStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var center = AnchorPoint(step.Target, cue);
        var size = Math.Max(1f, (float)step.SizePixels);
        var openOffset = Math.Max(0f, (float)step.OpenOffsetPixels);
        var closedOffset = Math.Max(0f, Math.Min(openOffset, (float)step.ClosedOffsetPixels));
        var isVertical = step.Axis == SpritePairAxis.Vertical;
        var width = isVertical ? size : size / 2f;
        var height = isVertical ? size / 2f : size;
        var first = CreateEffectVisual(Asset(cue, step.FirstSpriteKey), width, animated: false, height: height);
        var second = CreateEffectVisual(Asset(cue, step.SecondSpriteKey), width, animated: false, height: height);
        var layer = LayerFor(step.Layer, step.Target);

        first.Modulate = new Color(1, 1, 1, 0);
        second.Modulate = new Color(1, 1, 1, 0);
        PositionConvergingSprite(first, center, openOffset, isVertical, isFirst: true);
        PositionConvergingSprite(second, center, openOffset, isVertical, isFirst: false);
        layer.AddChild(first);
        layer.AddChild(second);

        try
        {
            await Animate(Math.Max(0, step.DurationMs), AnimationEasing.Linear, p =>
            {
                var offset = ResolveConvergingOffset(p, openOffset, closedOffset);
                var opacity = ResolveConvergingOpacity(p);
                PositionConvergingSprite(first, center, offset, isVertical, isFirst: true);
                PositionConvergingSprite(second, center, offset, isVertical, isFirst: false);
                var modulate = new Color(1, 1, 1, opacity);
                first.Modulate = modulate;
                second.Modulate = modulate;
            }, ct);
        }
        finally
        {
            first.QueueFree();
            second.QueueFree();
        }
    }

    private async Task RunAnchoredEffect(string assetId, ActorAnchor target, string? layerHint, int durationMs, float size, BattleVisualCue cue, CancellationToken ct)
    {
        var fullScene = target is ActorAnchor.Field or ActorAnchor.Scene;
        var visual = fullScene
            ? CreateEffectVisual(Asset(cue, assetId), BattleStage.SceneWidth, animated: true, height: BattleStage.SceneHeight, fill: true)
            : CreateEffectVisual(Asset(cue, assetId), size, animated: true);
        visual.Position = fullScene ? BattleStage.SceneCenter : AnchorPoint(target, cue);
        await WithNode(visual, LayerFor(layerHint, target), () => Delay(durationMs, ct));
    }

    private async Task RunParticles(EmitParticlesStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var layer = LayerFor(step.Layer, step.Origin);
        var asset = Asset(cue, step.ParticleAssetId);
        var visuals = Enumerable.Range(0, Math.Clamp(step.Count, 1, 24)).Select(_ => CreateEffectVisual(asset, 16f, animated: false)).ToArray();
        foreach (var visual in visuals)
        {
            visual.Position = origin;
            layer.AddChild(visual);
        }

        try
        {
            await Animate(Math.Max(step.DurationMs, step.ParticleLifetimeMs), AnimationEasing.CubicEaseOut, p =>
            {
                for (var index = 0; index < visuals.Length; index++)
                {
                    var angle = (float)(index * 2.399963229728653d % (Math.PI * 2d));
                    var distance = (float)((double)step.SpreadRadius * p * (0.55d + index % 5 * 0.11d));
                    visuals[index].Position = origin + Vector2.FromAngle(angle) * distance;
                    visuals[index].Modulate = new Color(1, 1, 1, (float)Math.Max(0d, 1d - p));
                }
            }, ct);
        }
        finally
        {
            foreach (var visual in visuals)
            {
                visual.QueueFree();
            }
        }
    }

    private async Task RunSparkleBurst(SparkleBurstStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var center = AnchorPoint(step.Target, cue);
        var count = Math.Clamp(step.Count, 1, 48);
        var size = Math.Max(1f, (float)step.SizePixels);
        var layer = LayerFor(step.Layer, step.Target);
        var tasks = new List<Task>(count);
        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var direction = Vector2.FromAngle((float)(index * 2.399963229728653d));
            var distance = (float)step.SpreadRadius * (0.45f + index / (float)count);
            var visual = CreateEffectVisual(null, size, animated: false, step.Color, star: true);
            visual.Position = center;
            tasks.Add(WithNode(visual, layer, () => Animate(step.DurationMs, AnimationEasing.CubicEaseOut, p =>
            {
                var glow = Mathf.Sin(Mathf.Pi * (float)p);
                var scale = 0.55f + glow * 0.75f;
                visual.Position = center + direction * distance * (float)p;
                visual.Scale = new Vector2(scale, scale);
                visual.Modulate = new Color(1, 1, 1, Math.Max(0f, glow));
            }, ct)));
            if (index < count - 1 && step.StaggerDelayMs > 0)
            {
                await Delay(step.StaggerDelayMs, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunRisingParticles(RisingParticlesStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var center = AnchorPoint(step.Target, cue);
        var count = Math.Clamp(step.Count, 1, 48);
        var size = Math.Max(1f, (float)step.SizePixels);
        var asset = string.IsNullOrWhiteSpace(step.ParticleAssetId) ? null : Asset(cue, step.ParticleAssetId);
        var layer = LayerFor(step.Layer, step.Target);
        var tasks = new List<Task>(count);

        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var x = center.X + CenteredNoise(index, 0d) * (float)step.SpreadX;
            var start = new Vector2(x, center.Y + 18f + Math.Abs(CenteredNoise(index + 7, 0d)) * 14f);
            var end = new Vector2(
                x + CenteredNoise(index + 17, 0d) * (float)step.SpreadX * 0.18f,
                center.Y - Math.Max(0f, (float)step.RiseDistance));
            var visual = CreateEffectVisual(asset, size, animated: false, step.Color);
            visual.Position = start;
            tasks.Add(WithNode(visual, layer, () => Animate(Math.Max(0, step.DurationMs), AnimationEasing.CubicEaseOut, p =>
            {
                var t = (float)p;
                var wobble = Mathf.Sin(t * Mathf.Tau) * size * 0.35f;
                visual.Position = new Vector2(Mathf.Lerp(start.X, end.X, t) + wobble, Mathf.Lerp(start.Y, end.Y, t));
                var scale = 0.45f + Mathf.Sin(Mathf.Pi * t) * 0.75f;
                visual.Scale = new Vector2(scale, scale);
                visual.Modulate = new Color(1, 1, 1, ProgressEnvelope(t));
            }, ct)));

            if (index < count - 1 && step.StaggerDelayMs > 0)
            {
                await Delay(step.StaggerDelayMs, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunFallingSprites(FallingSpritesStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var target = AnchorPoint(step.Target, cue);
        var count = Math.Clamp(step.Count, 1, 48);
        var size = Math.Max(1f, (float)step.SizePixels);
        var asset = Asset(cue, step.SpriteKey);
        var layer = LayerFor(step.Layer, step.Target);
        var tasks = new List<Task>(count);
        for (var index = 0; index < count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var x = target.X + CenteredNoise(index, 0d) * (float)step.SpreadX;
            var start = new Vector2(x, target.Y - (float)step.FallDistance - 20f * Math.Abs(CenteredNoise(index + 7, 0d)));
            var end = new Vector2(x + CenteredNoise(index + 17, 0d) * 14f, target.Y + CenteredNoise(index + 23, 0d) * 12f);
            var visual = CreateEffectVisual(asset, size, animated: false);
            visual.Position = start;
            tasks.Add(WithNode(visual, layer, () => Animate(step.DurationMs, AnimationEasing.CubicEaseIn, p =>
            {
                var t = (float)p;
                visual.Position = new Vector2(Mathf.Lerp(start.X, end.X, t), Mathf.Lerp(start.Y, end.Y, t * t));
                visual.Modulate = new Color(1, 1, 1, ProgressEnvelope(t));
                visual.RotationDegrees = t * 240f;
            }, ct)));
            if (index < count - 1 && step.StaggerDelayMs > 0)
            {
                await Delay(step.StaggerDelayMs, ct);
            }
        }

        await Task.WhenAll(tasks);
    }

    private async Task RunOrbitSprites(OrbitSpritesStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var center = AnchorPoint(step.Target, cue);
        var count = Math.Clamp(step.Count, 1, 24);
        var size = Math.Max(1f, (float)step.SizePixels);
        var radiusX = Math.Max(0f, (float)step.RadiusX);
        var radiusY = Math.Max(0f, (float)step.RadiusY);
        var orbits = (float)step.Orbits;
        var layer = LayerFor(step.Layer, step.Target);
        var asset = Asset(cue, step.SpriteKey);
        var visuals = Enumerable.Range(0, count).Select(_ => CreateEffectVisual(asset, size, animated: false)).ToArray();

        foreach (var visual in visuals)
        {
            layer.AddChild(visual);
        }

        try
        {
            await Animate(Math.Max(0, step.DurationMs), AnimationEasing.Linear, p =>
            {
                var t = (float)p;
                for (var index = 0; index < visuals.Length; index++)
                {
                    var phase = Mathf.Tau * index / visuals.Length + t * orbits * Mathf.Tau;
                    var yDepth = (Mathf.Sin(phase) + 1f) / 2f;
                    var scale = Mathf.Lerp(0.65f, 1.1f, yDepth);
                    visuals[index].Position = new Vector2(
                        center.X + Mathf.Cos(phase) * radiusX,
                        center.Y + Mathf.Sin(phase) * radiusY);
                    visuals[index].Scale = new Vector2(scale, scale);
                    visuals[index].Modulate = new Color(1, 1, 1, Mathf.Lerp(0.42f, 1f, yDepth));
                }
            }, ct);
        }
        finally
        {
            foreach (var visual in visuals)
            {
                visual.QueueFree();
            }
        }
    }

    private static Shader? cachedBeamShader;

    private const string BeamShaderCode = """
        shader_type canvas_item;
        render_mode blend_premul_alpha, unshaded;

        uniform float width = 800.0;
        uniform float height = 450.0;
        uniform float origin_x = 0.2;
        uniform float origin_y = 0.7;
        uniform float dest_x = 0.8;
        uniform float dest_y = 0.3;
        uniform float beam_width_px = 14.0;
        uniform float progress = 0.0;
        uniform vec4 beam_color = vec4(0.75, 0.82, 1.0, 1.0);

        float hash21(vec2 p)
        {
            vec3 p3 = fract(vec3(p.x, p.y, p.x) * vec3(0.1031, 0.11369, 0.13787));
            p3 += dot(p3, p3.yzx + 19.19);
            return fract((p3.x + p3.y) * p3.z);
        }

        float vnoise(vec2 p)
        {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = hash21(i);
            float b = hash21(i + vec2(1.0, 0.0));
            float c = hash21(i + vec2(0.0, 1.0));
            float d = hash21(i + vec2(1.0, 1.0));
            return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
        }

        float fbm(vec2 p)
        {
            float v = 0.0;
            float a = 0.5;
            for (int i = 0; i < 3; i++)
            {
                v += a * vnoise(p);
                p = vec2(p.x * 1.9 + p.y * 0.6, -p.x * 0.6 + p.y * 1.9);
                a *= 0.5;
            }
            return v;
        }

        void fragment()
        {
            vec2 coord = UV * vec2(max(width, 1.0), max(height, 1.0));
            float min_dim = min(max(width, 1.0), max(height, 1.0));
            vec2 origin = vec2(origin_x * width, origin_y * height);
            vec2 dest = vec2(dest_x * width, dest_y * height);
            vec2 seg = dest - origin;
            float seg_len = length(seg);
            float p = clamp(progress, 0.0, 1.0);
            if (seg_len < 1.0)
            {
                COLOR = vec4(0.0);
            }
            else
            {
                vec2 dir = seg / seg_len;
                vec2 perp = vec2(-dir.y, dir.x);
                vec2 delta = coord - origin;
                float along_px = dot(delta, dir);
                float across_px = dot(delta, perp);
                float x = along_px / seg_len;

                float reach = smoothstep(0.0, 0.16, p);
                float span = smoothstep(-0.02, 0.02, x) * (1.0 - smoothstep(reach, reach + 0.05, x));
                float fade_in = smoothstep(0.0, 0.06, p);
                float fade_out = 1.0 - smoothstep(0.76, 1.0, p);
                float envelope = fade_in * fade_out;

                // Narrow beam dramatically into a crisp filament as it fades out
                float pinch = mix(0.28, 1.0, fade_out) * mix(0.65, 1.0, smoothstep(0.0, 0.14, p));
                float radius_px = max(beam_width_px * 0.62, 5.5) * pinch;
                float flow = p * 16.0;

                float turb = fbm(vec2(x * 7.5 - flow * 1.6, across_px / max(radius_px * 1.6, 1.0)));
                float wave = sin(x * 18.0 - flow * 2.4) * radius_px * 0.12 + (turb - 0.5) * radius_px * 0.28;
                float dist_px = abs(across_px - wave);

                // Layered hot core, plasma body, and wide atmospheric aura
                float pulse = 0.88 + 0.12 * sin(flow * 4.5 - x * 10.0);
                float core = (1.0 - smoothstep(radius_px * 0.10, radius_px * 0.58, dist_px)) * pulse;
                float plasma = (1.0 - smoothstep(radius_px * 0.35, radius_px * 1.55, dist_px)) * (0.65 + 0.45 * turb);
                float aura = (1.0 - smoothstep(radius_px * 0.90, radius_px * 3.10, dist_px)) * 0.42;

                // Twin helical energy ribbons coiling around the beam
                float helix_amp = radius_px * (1.05 + 0.25 * sin(x * 6.0));
                float h1 = abs(across_px - sin(x * 20.0 - flow * 2.8) * helix_amp);
                float h2 = abs(across_px + sin(x * 20.0 - flow * 2.8 + 1.57) * helix_amp * 0.85);
                float ribbon = ((1.0 - smoothstep(radius_px * 0.06, radius_px * 0.32, h1))
                    + (1.0 - smoothstep(radius_px * 0.06, radius_px * 0.28, h2)) * 0.72) * 0.85;

                // Energy sparks streaking along the beam
                vec2 sp_grid = vec2(x * 26.0 - flow * 2.2, across_px / max(radius_px * 0.9, 1.0));
                vec2 sp_cell = floor(sp_grid);
                vec2 sp_f = fract(sp_grid) - 0.5;
                float sp_seed = hash21(sp_cell);
                float sp_dist = length(vec2(sp_f.x * 0.55, sp_f.y * 1.4));
                float sparks = step(0.84, sp_seed)
                    * (1.0 - smoothstep(0.05, 0.26, sp_dist))
                    * (1.0 - smoothstep(radius_px * 0.5, radius_px * 2.8, abs(across_px))) * 0.9;

                float beam_alpha = (core * 1.05 + plasma * 0.72 + aura + ribbon + sparks) * span * envelope;

                // Muzzle charge flare at origin
                vec2 d_orig = coord - origin;
                float orig_r = length(d_orig);
                float orig_ang = atan(d_orig.y, d_orig.x);
                float orig_scale = max(radius_px * 2.2, 22.0);
                float orig_env = smoothstep(0.0, 0.06, p) * (1.0 - smoothstep(0.68, 1.0, p));
                float orig_core = (1.0 - smoothstep(orig_scale * 0.12, orig_scale * 0.65, orig_r)) * orig_env;
                float orig_rays = pow(abs(cos(orig_ang * 4.0 + flow * 0.6)), 10.0)
                    * (1.0 - smoothstep(orig_scale * 0.2, orig_scale * 1.45, orig_r)) * orig_env * 0.75;

                // Impact burst & shock ring at destination
                vec2 d_dest = coord - dest;
                float dest_r = length(d_dest);
                float dest_ang = atan(d_dest.y, d_dest.x);
                float dest_scale = max(radius_px * 3.1, 34.0);
                float dest_env = smoothstep(0.13, 0.24, p) * (1.0 - smoothstep(0.74, 1.0, p));
                float dest_core = (1.0 - smoothstep(dest_scale * 0.10, dest_scale * 0.68, dest_r)) * dest_env * 0.95;
                float dest_halo = (1.0 - smoothstep(dest_scale * 0.35, dest_scale * 1.35, dest_r)) * dest_env * 0.45;
                float dest_ring_r = mix(dest_scale * 0.25, dest_scale * 1.25, fract((p - 0.13) * 2.2));
                float dest_ring = (1.0 - smoothstep(2.0, 9.0, abs(dest_r - dest_ring_r))) * dest_env * 0.85;
                float dest_rays = pow(abs(cos(dest_ang * 5.0 - flow * 0.7)), 10.0)
                    * (1.0 - smoothstep(dest_scale * 0.18, dest_scale * 1.45, dest_r)) * dest_env * 0.80;

                float fx_alpha = orig_core * 0.9 + orig_rays + dest_core + dest_halo + dest_ring + dest_rays;
                float alpha = clamp(beam_alpha + fx_alpha, 0.0, 1.0) * COLOR.a;
                if (alpha < 0.002)
                {
                    COLOR = vec4(0.0);
                }
                else
                {
                    // Rich chromatic tinting: deep outer saturation -> beam_color -> hot white core
                    vec3 deep_col = beam_color.rgb * 0.55 + vec3(0.06, 0.08, 0.18);
                    vec3 bright_col = mix(beam_color.rgb, vec3(1.0), 0.35);
                    vec3 hot_white = vec3(1.0, 0.99, 0.97);

                    float energy = clamp(plasma * 0.7 + ribbon * 0.6 + dest_halo + orig_core * 0.5, 0.0, 1.0);
                    float hotness = clamp(core * 0.95 + orig_core * 0.85 + dest_core * 0.88 + dest_ring * 0.55 + sparks * 0.7, 0.0, 1.0);
                    vec3 col = mix(deep_col, bright_col, energy);
                    col = mix(col, hot_white, hotness * 0.86);
                    COLOR = vec4(col * alpha, alpha);
                }
            }
        }
        """;

    private async Task RunBeam(BeamStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var beamColor = ParseColor(step.Color);
        var beamWidthPx = Math.Max(4f, (float)step.WidthPixels);

        cachedBeamShader ??= new Shader { Code = BeamShaderCode };
        var material = new ShaderMaterial { Shader = cachedBeamShader };
        material.SetShaderParameter("width", BattleStage.SceneWidth);
        material.SetShaderParameter("height", BattleStage.SceneHeight);
        material.SetShaderParameter("origin_x", Math.Clamp(origin.X / BattleStage.SceneWidth, 0f, 1f));
        material.SetShaderParameter("origin_y", Math.Clamp(origin.Y / BattleStage.SceneHeight, 0f, 1f));
        material.SetShaderParameter("dest_x", Math.Clamp(destination.X / BattleStage.SceneWidth, 0f, 1f));
        material.SetShaderParameter("dest_y", Math.Clamp(destination.Y / BattleStage.SceneHeight, 0f, 1f));
        material.SetShaderParameter("beam_width_px", beamWidthPx);
        material.SetShaderParameter("beam_color", beamColor);
        material.SetShaderParameter("progress", 0f);

        var sceneSize = new Vector2(BattleStage.SceneWidth, BattleStage.SceneHeight);
        var quad = new ColorRect { Size = sceneSize, Material = material, MouseFilter = Control.MouseFilterEnum.Ignore };
        Node visual = quad;
        if (ShaderScale < 0.999f)
        {
            var targetSize = new Vector2I(
                Math.Max(1, Mathf.RoundToInt(sceneSize.X * ShaderScale)),
                Math.Max(1, Mathf.RoundToInt(sceneSize.Y * ShaderScale)));
            var target = new SubViewport
            {
                Size = targetSize,
                TransparentBg = true,
                Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            };
            quad.Size = targetSize;
            target.AddChild(quad);
            var presenter = new TextureRect
            {
                Texture = target.GetTexture(),
                Size = sceneSize,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha },
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            presenter.AddChild(target);
            visual = presenter;
        }

        await WithNode(visual, LayerFor(step.Layer, step.Destination), () =>
            Animate(step.DurationMs, AnimationEasing.Linear, p => material.SetShaderParameter("progress", (float)p), ct));
    }

    private async Task RunTrail(TrailStep step, BattleVisualCue cue, CancellationToken ct)
    {
        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var segmentCount = Math.Clamp(step.SegmentCount, 1, 16);
        var width = Math.Max(1f, (float)step.WidthPixels);
        var tailLength = Math.Clamp((float)step.TailLength, 0.01f, 1f);
        var color = ParseColor(step.Color);
        var layer = LayerFor(step.Layer, step.Destination);

        var segments = Enumerable.Range(0, segmentCount)
            .Select(index => new Line2D
            {
                Points = [origin, origin],
                Width = Math.Max(1f, width * (1f - index / (segmentCount * 1.28f))),
                DefaultColor = color,
                BeginCapMode = Line2D.LineCapMode.Round,
                EndCapMode = Line2D.LineCapMode.Round,
                Modulate = new Color(1, 1, 1, 0),
            })
            .ToArray();

        foreach (var segment in segments)
        {
            layer.AddChild(segment);
        }

        try
        {
            await Animate(Math.Max(0, step.DurationMs), AnimationEasing.CubicEaseOut, p =>
            {
                var t = (float)p;
                var envelope = ProgressEnvelope(t);
                for (var index = 0; index < segments.Length; index++)
                {
                    var lag = tailLength * index / Math.Max(1f, segments.Length);
                    var endProgress = Math.Clamp(t - lag, 0f, 1f);
                    var startProgress = Math.Clamp(endProgress - tailLength / Math.Max(2f, segments.Length), 0f, 1f);
                    var segmentStart = origin.Lerp(destination, startProgress);
                    var segmentEnd = origin.Lerp(destination, endProgress);
                    var depthOpacity = 1f - index / (segments.Length + 1f);

                    segments[index].Points = [segmentStart, segmentEnd];
                    segments[index].Modulate = new Color(1, 1, 1, endProgress <= 0.001f ? 0f : envelope * depthOpacity);
                }
            }, ct);
        }
        finally
        {
            foreach (var segment in segments)
            {
                segment.QueueFree();
            }
        }
    }

    private async Task RunShaderEffect(ShaderEffectStep step, BattleVisualCue cue, CancellationToken ct)
    {
        if (Asset(cue, step.ShaderAssetId) is not { } asset)
        {
            return;
        }

        var origin = AnchorPoint(step.Origin, cue);
        var destination = AnchorPoint(step.Destination, cue);
        var material = SkslTranslator.CreateMaterial(
            asset.SourcePath,
            BattleStage.SceneWidth,
            BattleStage.SceneHeight,
            new Vector2(origin.X / BattleStage.SceneWidth, origin.Y / BattleStage.SceneHeight),
            new Vector2(destination.X / BattleStage.SceneWidth, destination.Y / BattleStage.SceneHeight),
            step.Uniforms,
            ParseColor);
        if (material is null)
        {
            return;
        }

        var sceneSize = new Vector2(BattleStage.SceneWidth, BattleStage.SceneHeight);
        var quad = new ColorRect { Size = sceneSize, Material = material, MouseFilter = Control.MouseFilterEnum.Ignore };
        Node visual = quad;
        if (ShaderScale < 0.999f)
        {
            var targetSize = new Vector2I(
                Math.Max(1, Mathf.RoundToInt(sceneSize.X * ShaderScale)),
                Math.Max(1, Mathf.RoundToInt(sceneSize.Y * ShaderScale)));
            var target = new SubViewport
            {
                Size = targetSize,
                TransparentBg = true,
                Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            };
            quad.Size = targetSize;
            target.AddChild(quad);
            var presenter = new TextureRect
            {
                Texture = target.GetTexture(),
                Size = sceneSize,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha },
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            presenter.AddChild(target);
            visual = presenter;
        }

        ActiveShaderEffects++;
        try
        {
            await WithNode(visual, LayerFor(step.Layer, step.Destination), () =>
                Animate(step.DurationMs, step.Easing, p => material.SetShaderParameter("progress", (float)p), ct));
        }
        finally
        {
            ActiveShaderEffects--;
        }
    }

    private Node2D CreateParticleVisual(
        PackAssetReference? asset,
        float width,
        float height,
        string? color,
        PackAssetReference? shaderAsset,
        IReadOnlyDictionary<string, ShaderUniformValue>? shaderUniforms,
        int particleIndex)
    {
        if (shaderAsset is not null && File.Exists(shaderAsset.SourcePath))
        {
            var uniforms = ParticleShaderUniforms(shaderUniforms, particleIndex);
            var material = SkslTranslator.CreateMaterial(
                shaderAsset.SourcePath,
                width,
                height,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                uniforms,
                ParseColor);
            if (material is not null)
            {
                return new ShaderQuadNode(material, width, height);
            }
        }

        return CreateEffectVisual(asset, width, animated: false, color, height: height);
    }

    private static IReadOnlyDictionary<string, ShaderUniformValue> ParticleShaderUniforms(
        IReadOnlyDictionary<string, ShaderUniformValue>? shaderUniforms,
        int particleIndex)
    {
        var uniforms = shaderUniforms is null
            ? new Dictionary<string, ShaderUniformValue>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, ShaderUniformValue>(shaderUniforms, StringComparer.OrdinalIgnoreCase);

        var baseSeed = uniforms.TryGetValue("seed", out var value) && value is ShaderUniformValue.Number seed
            ? seed.Value
            : 1m;
        uniforms["seed"] = new ShaderUniformValue.Number(baseSeed + particleIndex * 0.73m);
        return uniforms;
    }

    private static string AttachmentKey(BattleVisualAttachment attachment) =>
        $"{attachment.Scope}:{attachment.OwnerId}:{attachment.Id}";

    private static bool RequiresAttachmentVisualReplacement(BattleVisualAttachment current, BattleVisualAttachment next)
    {
        if (current.Kind != next.Kind)
        {
            return true;
        }

        return current.Kind switch
        {
            VisualAttachmentKind.Asset => !string.Equals(current.Asset?.Id, next.Asset?.Id, StringComparison.OrdinalIgnoreCase)
                                          || current.Loop != next.Loop,
            VisualAttachmentKind.Shield => !string.Equals(current.Color, next.Color, StringComparison.OrdinalIgnoreCase)
                                           || current.Opacity != next.Opacity,
            VisualAttachmentKind.Animation => !Equals(current.Animation, next.Animation)
                                              || current.Loop != next.Loop,
            VisualAttachmentKind.SpriteCluster => !string.Equals(current.Asset?.Id, next.Asset?.Id, StringComparison.OrdinalIgnoreCase)
                                                  || current.SpriteCluster != next.SpriteCluster,
            _ => false,
        };
    }

    private static Node2D CreateAttachmentVisual(BattleVisualAttachment attachment)
    {
        switch (attachment.Kind)
        {
            case VisualAttachmentKind.Shield:
                return new ShieldAttachmentNode(ParseColor(attachment.Color), (float)attachment.Opacity);
            case VisualAttachmentKind.Animation:
                return new Node2D { Visible = false };
            case VisualAttachmentKind.SpriteCluster:
                return attachment.SpriteCluster is null
                    ? new Node2D { Visible = false }
                    : new SpriteClusterAttachmentNode(attachment.Asset, attachment.SpriteCluster);
            default:
                var visual = CreateEffectVisual(attachment.Asset, 96f, animated: attachment.Loop, loop: attachment.Loop);
                visual.Modulate = new Color(1, 1, 1, 0.86f);
                return visual;
        }
    }

    private static bool ShouldStartAttachmentAnimation(MountedVisualAttachment mounted) =>
        mounted.Attachment.Kind == VisualAttachmentKind.Animation
        && mounted.Attachment.Animation is not null
        && mounted.AnimationTask is null;

    private void StartAttachmentAnimation(MountedVisualAttachment mounted)
    {
        if (!ShouldStartAttachmentAnimation(mounted))
        {
            return;
        }

        var source = new CancellationTokenSource();
        mounted.AnimationCancellation = source;
        mounted.AnimationTask = RunAttachmentAnimationLoop(mounted, source.Token);
        ObserveAttachmentAnimation(mounted.AnimationTask, source);
    }

    private async Task RunAttachmentAnimationLoop(MountedVisualAttachment mounted, CancellationToken ct)
    {
        await RunWithActorAnimationPauseScope(async () =>
        {
            try
            {
                do
                {
                    var attachment = mounted.Attachment;
                    if (attachment.Animation is null)
                    {
                        return;
                    }

                    var cue = new BattleVisualCue(
                        attachment.Animation,
                        attachment.OwnerId,
                        attachment.OwnerId,
                        attachment.Id,
                        attachment.Assets,
                        []);
                    await RunStep(attachment.Animation, cue, ct);

                    if (!attachment.Loop)
                    {
                        return;
                    }

                    await Delay(AttachmentLoopDelayMs, ct);
                }
                while (!ct.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
        });
    }

    private static void StopAttachmentAnimation(MountedVisualAttachment mounted)
    {
        if (mounted.AnimationTask is { IsCompleted: false })
        {
            mounted.AnimationCancellation?.Cancel();
        }

        mounted.AnimationCancellation = null;
        mounted.AnimationTask = null;
    }

    private static void ObserveAttachmentAnimation(Task task, CancellationTokenSource source)
    {
        _ = task.ContinueWith(
            completed =>
            {
                if (completed.IsFaulted)
                {
                    GD.PushWarning($"Visual attachment animation failed: {completed.Exception?.GetBaseException().Message}");
                }

                source.Dispose();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void PositionAttachment(Node2D visual, BattleVisualAttachment attachment)
    {
        visual.Position = AttachmentAnchorPoint(attachment);
    }

    private void PositionMountedAttachments()
    {
        foreach (var mounted in mountedAttachments.Values)
        {
            PositionAttachment(mounted.Visual, mounted.Attachment);
        }
    }

    private Vector2 AttachmentAnchorPoint(BattleVisualAttachment attachment)
    {
        if (attachment.Scope == VisualAttachmentScope.Field)
        {
            return BattleStage.SceneCenter;
        }

        var actor = ActorFromId(attachment.OwnerId);
        return ResolveAnchorPoint(attachment.Target, actor.IsPlayerSide, actor.CurrentHostRect);
    }

    private async Task PlaySound(BattleVisualCue cue, string soundId, decimal pitch, decimal volume, int delayMs, CancellationToken ct)
    {
        await Delay(delayMs, ct);
        if (Asset(cue, soundId) is { } asset)
        {
            audio.PlaySound(asset.SourcePath, (float)pitch, (float)volume);
        }
    }

    private Task MoveActor(ActorNode actor, Vector2 delta, int durationMs, AnimationEasing easing, CancellationToken ct)
    {
        var start = actor.Offset;
        var end = start + delta;
        return Animate(durationMs, easing, p => actor.Offset = start.Lerp(end, (float)p), ct);
    }

    private Vector2 ForwardOffset(ActorNode actor, BattleVisualCue cue, float distance, float vertical)
    {
        var opponent = AnchorPoint(actor.IsPlayerSide ? ActorAnchor.Target : ActorAnchor.User, cue);
        var direction = opponent - actor.BaseCenter;
        direction = direction.Length() <= 0.001f ? new Vector2(actor.IsPlayerSide ? 1f : -1f, 0f) : direction.Normalized();
        return new Vector2(direction.X * distance, direction.Y * distance + vertical);
    }

    private async Task Envelope(float peak, int fadeInMs, int holdMs, int fadeOutMs, Action<float> apply, CancellationToken ct)
    {
        try
        {
            await Animate(Math.Max(0, fadeInMs), AnimationEasing.CubicEaseOut, p => apply(Mathf.Lerp(0f, peak, (float)p)), ct);
            await Delay(holdMs, ct);
            if (fadeOutMs > 0)
            {
                await Animate(fadeOutMs, AnimationEasing.CubicEaseIn, p => apply(Mathf.Lerp(peak, 0f, (float)p)), ct);
            }
        }
        finally
        {
            apply(0f);
        }
    }

    private static async Task WithNode(Node node, Node parent, Func<Task> run)
    {
        parent.AddChild(node);
        try
        {
            await run();
        }
        finally
        {
            node.QueueFree();
        }
    }

    private async Task Animate(int durationMs, AnimationEasing easing, Action<double> apply, CancellationToken ct)
    {
        if (durationMs > 0)
        {
            var scaledDurationMs = durationMs / (double)Math.Clamp(SpeedMultiplier, 0.5f, 4f);
            var start = Time.GetTicksUsec();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var progress = (Time.GetTicksUsec() - start) / 1000d / scaledDurationMs;
                if (progress >= 1d)
                {
                    break;
                }

                apply(Ease(easing, progress));
                await NextFrame();
            }
        }

        apply(1d);
    }

    private async Task Delay(int durationMs, CancellationToken ct)
    {
        if (durationMs <= 0)
        {
            return;
        }

        var scaledDurationMs = durationMs / (double)Math.Clamp(SpeedMultiplier, 0.5f, 4f);
        var start = Time.GetTicksUsec();
        while ((Time.GetTicksUsec() - start) / 1000d < scaledDurationMs)
        {
            ct.ThrowIfCancellationRequested();
            await NextFrame();
        }
    }

    private SignalAwaiter NextFrame() => stage.ToSignal(stage.GetTree(), SceneTree.SignalName.ProcessFrame);

    private Vector2 AnchorPoint(ActorAnchor anchor, BattleVisualCue cue)
    {
        if (!TryActor(anchor, cue, out var actor))
        {
            return BattleStage.SceneCenter;
        }

        return ResolveAnchorPoint(anchor, actor.IsPlayerSide, actor.HostRect);
    }

    private static Vector2 ResolveAnchorPoint(ActorAnchor anchor, bool isPlayerSide, Rect2 bounds)
    {
        var center = bounds.GetCenter();
        var front = new Vector2(bounds.Size.X * 0.35f, bounds.Size.Y * 0.2f) * (isPlayerSide ? new Vector2(1, -1) : new Vector2(-1, 1));
        var bench = new Vector2(bounds.Size.X * 0.5f, bounds.Size.Y * 0.25f) * (isPlayerSide ? new Vector2(-1, 1) : new Vector2(1, -1));
        return anchor switch
        {
            ActorAnchor.UserFront or ActorAnchor.TargetFront or ActorAnchor.ProjectileOrigin => center + front,
            ActorAnchor.UserBack or ActorAnchor.TargetBack => center - front,
            ActorAnchor.UserBench or ActorAnchor.TargetBench => center + bench,
            _ => center,
        };
    }

    private bool TryActor(ActorAnchor anchor, BattleVisualCue cue, out ActorNode actor)
    {
        switch (anchor)
        {
            case ActorAnchor.User or ActorAnchor.UserFront or ActorAnchor.UserBack or ActorAnchor.UserBench or ActorAnchor.ProjectileOrigin:
                actor = ActorFromId(cue.SubjectId);
                return true;
            case ActorAnchor.Target or ActorAnchor.TargetFront or ActorAnchor.TargetBack or ActorAnchor.TargetCenter or ActorAnchor.TargetBench:
                actor = ActorFromId(cue.TargetId);
                return true;
            default:
                actor = stage.Player;
                return false;
        }
    }

    private ActorNode ActorFromId(string? battleId) =>
        battleId?.StartsWith("rival", StringComparison.OrdinalIgnoreCase) == true ? stage.Enemy : stage.Player;

    private static string? ArchetypeId(BattleVisualCue cue, ActorAnchor anchor) => anchor switch
    {
        ActorAnchor.User or ActorAnchor.UserFront or ActorAnchor.UserBack or ActorAnchor.UserBench or ActorAnchor.ProjectileOrigin => cue.SubjectArchetypeId,
        ActorAnchor.Target or ActorAnchor.TargetFront or ActorAnchor.TargetBack or ActorAnchor.TargetCenter or ActorAnchor.TargetBench => cue.TargetArchetypeId,
        _ => null,
    };

    private static PackAssetReference? Asset(BattleVisualCue cue, string assetId) =>
        cue.Assets.TryGetValue(assetId, out var asset) ? asset : null;

    private Node2D LayerFor(string? hint, ActorAnchor anchor)
    {
        var byAnchor = anchor switch
        {
            ActorAnchor.UserBack or ActorAnchor.TargetBack => StageLayer.BetweenActors,
            ActorAnchor.Scene or ActorAnchor.Field => StageLayer.SceneOverlay,
            _ => StageLayer.FrontActors,
        };
        if (string.IsNullOrWhiteSpace(hint))
        {
            return stage.Layer(byAnchor);
        }

        var normalized = hint.Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
        return stage.Layer(normalized switch
        {
            "background" or "back" or "behind" => StageLayer.Background,
            "betweenactor" or "betweenactors" or "between" or "behindactor" or "behindactors" => StageLayer.BetweenActors,
            "frontactor" or "frontactors" or "actor" or "actors" or "effect" or "impact" => StageLayer.FrontActors,
            "sceneoverlay" or "scene" or "screen" or "field" => StageLayer.SceneOverlay,
            "topoverlay" or "top" or "status" or "ui" => StageLayer.TopOverlay,
            _ => byAnchor,
        });
    }

    public static Node2D CreateEffectVisual(
        PackAssetReference? asset,
        float size,
        bool animated,
        string? color = null,
        bool star = false,
        float? height = null,
        bool fill = false,
        bool loop = true)
    {
        var resolvedHeight = height ?? size;
        if (asset is not null && !string.Equals(asset.Kind, "sound", StringComparison.OrdinalIgnoreCase))
        {
            var isAnimated = animated
                             || string.Equals(asset.Kind, "spriteSheetAnimation", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(asset.Kind, "animatedSprite", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(Path.GetExtension(asset.SourcePath), ".gif", StringComparison.OrdinalIgnoreCase);
            if (SpriteAssets.Load(asset.SourcePath, isAnimated) is { } clip)
            {
                return new PackSprite { Clip = clip, BoxSize = new Vector2(size, resolvedHeight), Fill = fill, Loop = loop };
            }
        }

        return new ProceduralShape
        {
            Dimensions = new Vector2(size, resolvedHeight),
            Star = star,
            Fill = ParseColor(color ?? (star ? "#CCFFDD" : "#F2C94C")),
        };
    }

    private static ColorRect SceneRect(Color color) => new()
    {
        Size = new Vector2(BattleStage.SceneWidth, BattleStage.SceneHeight),
        Color = color,
        Modulate = new Color(1, 1, 1, 0),
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    /// <summary>Pack colours use the Avalonia notation, where 8 digits mean #AARRGGBB.</summary>
    public static Color ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Colors.White;
        }

        var text = value.Trim();
        if (text.Length == 9 && text[0] == '#')
        {
            text = $"#{text[3..]}{text[1..3]}";
        }

        return Color.FromString(text, Colors.White);
    }

    private static double Ease(AnimationEasing easing, double progress) => easing switch
    {
        AnimationEasing.CubicEaseIn => progress * progress * progress,
        AnimationEasing.CubicEaseOut => 1d - Math.Pow(1d - progress, 3d),
        _ => progress,
    };

    private static float ProgressEnvelope(float progress) => progress switch
    {
        < 0.12f => progress / 0.12f,
        > 0.86f => Math.Max(0f, (1f - progress) / 0.14f),
        _ => 1f,
    };

    private static float CenteredNoise(int index, double seed)
    {
        var value = Math.Sin((index + 1d) * 12.9898d + seed * 78.233d) * 43758.5453d;
        return (float)((value - Math.Floor(value)) * 2d - 1d);
    }

    private static Vector2 Normalize(Vector2 vector)
    {
        var length = vector.Length();
        return length <= 0.001f ? Vector2.Zero : vector / length;
    }

    private static Vector2 ArcPoint(Vector2 origin, Vector2 destination, float arcHeight, float progress) =>
        new(
            Mathf.Lerp(origin.X, destination.X, progress),
            Mathf.Lerp(origin.Y, destination.Y, progress) - Mathf.Sin(progress * Mathf.Pi) * arcHeight);

    private static Vector2 ArcTangent(Vector2 origin, Vector2 destination, float arcHeight, float progress) =>
        new(
            destination.X - origin.X,
            destination.Y - origin.Y - Mathf.Cos(progress * Mathf.Pi) * Mathf.Pi * arcHeight);

    private static Vector2 QuadraticBezier(Vector2 origin, Vector2 control, Vector2 destination, float progress)
    {
        var inverse = 1f - progress;
        return inverse * inverse * origin + 2f * inverse * progress * control + progress * progress * destination;
    }

    private static Vector2 QuadraticBezierTangent(Vector2 origin, Vector2 control, Vector2 destination, float progress)
    {
        var inverse = 1f - progress;
        return 2f * inverse * (control - origin) + 2f * progress * (destination - control);
    }

    private static float VectorAngleDegrees(Vector2 vector) =>
        vector.LengthSquared() < 0.000001f ? 0f : Mathf.RadToDeg(vector.Angle());

    private static void PositionConvergingSprite(Node2D visual, Vector2 center, float offset, bool isVertical, bool isFirst)
    {
        var signedOffset = isFirst ? -offset : offset;
        visual.Position = new Vector2(
            center.X + (isVertical ? 0f : signedOffset),
            center.Y + (isVertical ? signedOffset : 0f));
    }

    private static float ResolveConvergingOffset(double progress, float openOffset, float closedOffset)
    {
        const double fadeInEnd = 0.15d;
        const double snapEnd = 0.45d;
        const double holdEnd = 0.65d;

        if (progress < fadeInEnd)
        {
            return openOffset;
        }

        if (progress < snapEnd)
        {
            var local = (progress - fadeInEnd) / (snapEnd - fadeInEnd);
            var eased = local * local;
            return Mathf.Lerp(openOffset, closedOffset, (float)eased);
        }

        if (progress < holdEnd)
        {
            return closedOffset;
        }

        var reopen = (progress - holdEnd) / (1d - holdEnd);
        return Mathf.Lerp(closedOffset, openOffset * 0.3f, (float)reopen);
    }

    private static float ResolveConvergingOpacity(double progress)
    {
        const double fadeInEnd = 0.15d;
        const double holdEnd = 0.65d;

        if (progress < fadeInEnd)
        {
            return (float)(progress / fadeInEnd);
        }

        return progress < holdEnd
            ? 1f
            : (float)Math.Max(0d, 1d - (progress - holdEnd) / (1d - holdEnd));
    }

    private sealed class ActorAnimationPauseScope(long leaseId)
    {
        private readonly HashSet<ActorNode> actors = [];

        public long LeaseId { get; } = leaseId;

        public bool Acquire(ActorNode actor) => actors.Add(actor);

        public bool Release(ActorNode actor) => actors.Remove(actor);

        public ActorNode[] Drain()
        {
            var active = actors.ToArray();
            actors.Clear();
            return active;
        }
    }

    private sealed class ActorAnimationPauseState(bool originalPlaybackPaused)
    {
        public bool OriginalPlaybackPaused { get; } = originalPlaybackPaused;

        public HashSet<long> ActiveLeaseIds { get; } = [];
    }

    private sealed class MountedActorSurface(Node2D visual, Node2D layer, Vector2 originOffset)
    {
        public Node2D Visual { get; } = visual;

        public Node2D Layer { get; set; } = layer;

        public Vector2 OriginOffset { get; set; } = originOffset;
    }

    private sealed class MountedVisualAttachment(BattleVisualAttachment attachment, Node2D visual, Node2D layer)
    {
        public BattleVisualAttachment Attachment { get; set; } = attachment;

        public Node2D Visual { get; } = visual;

        public Node2D Layer { get; set; } = layer;

        public CancellationTokenSource? AnimationCancellation { get; set; }

        public Task? AnimationTask { get; set; }
    }
}
