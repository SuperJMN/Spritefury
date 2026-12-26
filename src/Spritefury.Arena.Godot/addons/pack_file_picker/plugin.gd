@tool
extends EditorPlugin

var export_plugin: AndroidExportPlugin


func _enter_tree() -> void:
	export_plugin = AndroidExportPlugin.new()
	add_export_plugin(export_plugin)


func _exit_tree() -> void:
	remove_export_plugin(export_plugin)
	export_plugin = null


class AndroidExportPlugin extends EditorExportPlugin:
	const SOURCE := "res://addons/pack_file_picker/android/PackFilePicker.java"
	const DESTINATION := "res://android/build/src/com/superjmn/spritefury/packpicker"

	func _get_name() -> String:
		return "PackFilePicker"

	func _supports_platform(platform: EditorExportPlatform) -> bool:
		return platform is EditorExportPlatformAndroid

	# The Gradle build compiles every source under android/build/src, so the class needs no prebuilt AAR.
	func _export_begin(features: PackedStringArray, _is_debug: bool, _path: String, _flags: int) -> void:
		if not features.has("android"):
			return
		DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(DESTINATION))
		var error := DirAccess.copy_absolute(
			ProjectSettings.globalize_path(SOURCE),
			ProjectSettings.globalize_path(DESTINATION.path_join("PackFilePicker.java")))
		if error != OK:
			push_error("PackFilePicker: cannot copy the Android source (%s)." % error_string(error))

	func _get_android_manifest_application_element_contents(_platform: EditorExportPlatform, _debug: bool) -> String:
		return '<meta-data android:name="org.godotengine.plugin.v2.PackFilePicker" android:value="com.superjmn.spritefury.packpicker.PackFilePicker" />\n'
