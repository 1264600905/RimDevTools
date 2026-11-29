using System;
using System.IO;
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
            var configured = ReadConfiguredDirectory();
            if (!string.IsNullOrWhiteSpace(configured)) return ValidateDirectory(configured);
            var project = ManualProjectBinding.Resolve();
            return ValidateDirectory(System.IO.Path.GetDirectoryName(CharacterLibraryFile.DefaultPath(project.Root)));
        }

        internal static CharacterLibraryStore Open()
        {
            var selection = ResolveCurrent();
            return new CharacterLibraryStore(selection.Path);
        }

        internal static void SelectDirectory(string directory)
        {
            var selection = ValidateDirectory(directory);
            var path = System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, SettingsFileName);
            Directory.CreateDirectory(GenFilePaths.ConfigFolderPath);
            File.WriteAllText(path, JsonSerializer.Serialize(new { schemaVersion = 1, directory = selection.Directory }));
        }

        private static CharacterLibrarySelection ValidateDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidDataException("角色库目录不能为空。");
            var full = System.IO.Path.GetFullPath(directory);
            if (File.Exists(CharacterLibraryFile.PathForDirectory(full)) && new FileInfo(CharacterLibraryFile.PathForDirectory(full)).Length > CharacterLibraryFile.MaxFileLength)
                throw new InvalidDataException("角色库清单超过 64 MiB。");
            Directory.CreateDirectory(full);
            return new CharacterLibrarySelection { Directory = full };
        }

        private static string ReadConfiguredDirectory()
        {
            var path = System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, SettingsFileName);
            if (!File.Exists(path)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("schemaVersion", out var version) || version.GetInt32() != 1) throw new InvalidDataException("角色库路径设置版本不受支持。");
            return document.RootElement.TryGetProperty("directory", out var directory) ? directory.GetString() : null;
        }
    }
}
