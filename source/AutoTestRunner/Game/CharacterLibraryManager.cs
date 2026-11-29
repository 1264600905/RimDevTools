using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using LogSyncMod.AutoTest.Scenarios;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal sealed class CharacterLibrarySelection
    {
        internal string Directory;
        internal string Path => CharacterLibraryFile.PathForDirectory(Directory);
    }

    internal static class CharacterLibraryManager
    {
        private const string SettingsFileName = "LogSyncMod.CharacterLibrary.json";

        internal static CharacterLibrarySelection ResolveCurrent()
        {
            var project = ManualProjectBinding.Resolve();
            var configured = ReadConfiguredDirectory(project.Identity);
            var directory = string.IsNullOrWhiteSpace(configured) ? System.IO.Path.GetDirectoryName(CharacterLibraryFile.DefaultPath(project.Root)) : configured;
            return ValidateDirectory(directory, create: false);
        }

        internal static CharacterLibraryStore Open() => new CharacterLibraryStore(ResolveCurrent().Path);

        internal static void SelectDirectory(string directory)
        {
            var project = ManualProjectBinding.Resolve();
            var selection = ValidateDirectory(directory, create: false);
            var path = System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, SettingsFileName);
            Directory.CreateDirectory(GenFilePaths.ConfigFolderPath);
            var settings = File.Exists(path) ? JsonSerializer.Deserialize<CharacterLibrarySettings>(File.ReadAllText(path)) : new CharacterLibrarySettings();
            settings.Projects ??= new System.Collections.Generic.List<CharacterLibraryProjectSetting>();
            settings.Projects.RemoveAll(item => string.Equals(item.Identity, project.Identity, StringComparison.OrdinalIgnoreCase));
            settings.Projects.Add(new CharacterLibraryProjectSetting { Identity = project.Identity, Directory = selection.Directory });
            File.WriteAllText(path, JsonSerializer.Serialize(settings));
        }

        private static CharacterLibrarySelection ValidateDirectory(string directory, bool create)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidDataException("CHARACTER_LIBRARY_PATH_UNAVAILABLE: directory is empty");
            var full = System.IO.Path.GetFullPath(directory);
            if (File.Exists(CharacterLibraryFile.PathForDirectory(full)) && new FileInfo(CharacterLibraryFile.PathForDirectory(full)).Length > CharacterLibraryFile.MaxFileLength)
                throw new InvalidDataException("CHARACTER_LIBRARY_PATH_UNAVAILABLE: library exceeds 64 MiB");
            if (create) Directory.CreateDirectory(full);
            return new CharacterLibrarySelection { Directory = full };
        }

        private static string ReadConfiguredDirectory(string identity)
        {
            var path = System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, SettingsFileName);
            if (!File.Exists(path)) return null;
            var settings = JsonSerializer.Deserialize<CharacterLibrarySettings>(File.ReadAllText(path));
            return settings?.Projects?.FirstOrDefault(item => string.Equals(item.Identity, identity, StringComparison.OrdinalIgnoreCase))?.Directory;
        }

        private sealed class CharacterLibrarySettings
        { public System.Collections.Generic.List<CharacterLibraryProjectSetting> Projects { get; set; } = new(); }
        private sealed class CharacterLibraryProjectSetting
        { public string Identity { get; set; } public string Directory { get; set; } }
    }
}
