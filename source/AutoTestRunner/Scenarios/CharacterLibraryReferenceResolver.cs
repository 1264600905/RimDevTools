using System;
using System.IO;

namespace LogSyncMod.AutoTest.Scenarios
{
    public sealed class CharacterLibraryReference
    {
        public string OriginalProject { get; set; }
        public string ResolvedDirectory { get; set; }
        public string RecordId { get; set; }
        public string GroupId { get; set; }
        public bool IsGroup => !string.IsNullOrWhiteSpace(GroupId);
    }

    public static class CharacterLibraryReferenceResolver
    {
        public static string ResolveDirectory(string scenePath, string projectReference)
        {
            if (string.IsNullOrWhiteSpace(scenePath)) throw new ArgumentException("Scene path is required.", nameof(scenePath));
            var sceneDirectory = Directory.Exists(scenePath) ? Path.GetFullPath(scenePath) : Path.GetDirectoryName(Path.GetFullPath(scenePath));
            if (string.IsNullOrWhiteSpace(sceneDirectory)) throw new InvalidDataException("Scene path has no directory.");
            if (!string.IsNullOrWhiteSpace(projectReference))
            {
                var candidate = Path.GetFullPath(Path.IsPathRooted(projectReference) ? projectReference : Path.Combine(sceneDirectory, projectReference));
                if (File.Exists(Path.Combine(candidate, CharacterLibraryFile.FileName))) return candidate;
                var projectData = Path.Combine(candidate, ".tools", "ProjectData");
                return File.Exists(Path.Combine(projectData, CharacterLibraryFile.FileName)) ? projectData : throw new FileNotFoundException("Character library was not found for project reference.", CharacterLibraryFile.PathForDirectory(candidate));
            }
            var cursor = sceneDirectory;
            for (var depth = 0; depth <= 3; depth++)
            {
                var candidate = Path.Combine(cursor, ".tools", "ProjectData");
                if (File.Exists(Path.Combine(candidate, CharacterLibraryFile.FileName))) return candidate;
                candidate = cursor;
                if (File.Exists(Path.Combine(candidate, CharacterLibraryFile.FileName))) return candidate;
                var parent = Directory.GetParent(cursor)?.FullName;
                if (string.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase) || parent == null) break;
                cursor = parent;
            }
            throw new FileNotFoundException("No character library found within three parent levels of the scene.");
        }

        public static CharacterLibraryReference ForRecord(string scenePath, string project, string id)
            => new CharacterLibraryReference { OriginalProject = project, ResolvedDirectory = ResolveDirectory(scenePath, project), RecordId = id };

        public static CharacterLibraryReference ForGroup(string scenePath, string project, string id)
            => new CharacterLibraryReference { OriginalProject = project, ResolvedDirectory = ResolveDirectory(scenePath, project), GroupId = id };
    }
}
