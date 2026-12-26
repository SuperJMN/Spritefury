package com.superjmn.spritefury.packpicker;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.provider.OpenableColumns;
import android.util.Log;

import androidx.annotation.NonNull;

import org.godotengine.godot.Godot;
import org.godotengine.godot.plugin.GodotPlugin;
import org.godotengine.godot.plugin.SignalInfo;
import org.godotengine.godot.plugin.UsedByGodot;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.Arrays;
import java.util.HashSet;
import java.util.Set;

/**
 * Opens the system document picker and hands the game a private copy of the chosen file. Godot's own picker turns the
 * document into a /storage path, which scoped storage does not let the app open; the permission belongs to the URI.
 */
public class PackFilePicker extends GodotPlugin {
	private static final String TAG = "PackFilePicker";
	private static final int REQUEST_CODE = 4207;
	private static final String PICKED = "file_picked";
	private static final String FAILED = "pick_failed";

	public PackFilePicker(Godot godot) {
		super(godot);
	}

	@NonNull
	@Override
	public String getPluginName() {
		return TAG;
	}

	@NonNull
	@Override
	public Set<SignalInfo> getPluginSignals() {
		return new HashSet<>(Arrays.asList(new SignalInfo(PICKED, String.class), new SignalInfo(FAILED, String.class)));
	}

	@UsedByGodot
	public void pick() {
		runOnUiThread(() -> {
			// Android has no MIME type for .fury, so the picker cannot filter by it.
			Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT)
					.addCategory(Intent.CATEGORY_OPENABLE)
					.setType("*/*");
			try {
				getActivity().startActivityForResult(intent, REQUEST_CODE);
			} catch (ActivityNotFoundException exception) {
				Log.w(TAG, "No document picker", exception);
				emitSignal(FAILED, "este dispositivo no tiene selector de archivos");
			}
		});
	}

	@Override
	public void onMainActivityResult(int requestCode, int resultCode, Intent data) {
		if (requestCode != REQUEST_CODE || resultCode != Activity.RESULT_OK || data == null || data.getData() == null) {
			return;
		}

		Uri uri = data.getData();
		new Thread(() -> {
			try {
				emitSignal(PICKED, copyToCache(uri).getAbsolutePath());
			} catch (IOException | RuntimeException exception) {
				Log.e(TAG, "Cannot read " + uri, exception);
				emitSignal(FAILED, "no se pudo leer el archivo elegido");
			}
		}, TAG).start();
	}

	private File copyToCache(Uri uri) throws IOException {
		File directory = new File(getActivity().getCacheDir(), "picked-packs");
		if (!directory.isDirectory() && !directory.mkdirs()) {
			throw new IOException("Cannot create " + directory);
		}
		File[] previous = directory.listFiles();
		if (previous != null) {
			for (File file : previous) {
				file.delete();
			}
		}

		File copy = new File(directory, displayName(uri));
		try (InputStream input = getActivity().getContentResolver().openInputStream(uri)) {
			if (input == null) {
				throw new IOException("The provider returned no content");
			}
			try (OutputStream output = new FileOutputStream(copy)) {
				byte[] buffer = new byte[1 << 16];
				int read;
				while ((read = input.read(buffer)) != -1) {
					output.write(buffer, 0, read);
				}
			}
		}
		return copy;
	}

	private String displayName(Uri uri) {
		String name = null;
		try (Cursor cursor = getActivity().getContentResolver()
				.query(uri, new String[] { OpenableColumns.DISPLAY_NAME }, null, null, null)) {
			if (cursor != null && cursor.moveToFirst()) {
				name = cursor.getString(0);
			}
		}
		// The provider chooses this text: keep only a file name.
		name = name == null ? "" : new File(name).getName();
		return name.isEmpty() || name.equals(".") || name.equals("..") ? "pack.fury" : name;
	}
}
