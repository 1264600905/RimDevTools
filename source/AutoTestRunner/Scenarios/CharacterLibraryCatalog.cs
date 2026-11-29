using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LogSyncMod.AutoTest.Scenarios
{
    public sealed class CharacterLibraryStatus
    {
        public string Path { get; set; }
        public bool Exists { get; set; }
        public bool IsValid { get; set; }
        public string Error { get; set; }
        public int CharacterCount { get; set; }
        public int GroupCount { get; set; }
        public DateTime? LastWriteUtc { get; set; }
        public string ContentHash { get; set; }
    }

    public sealed class CharacterLibrarySearchResult
    {
        public IReadOnlyList<CharacterLibraryRecord> Characters { get; set; }
        public IReadOnlyList<CharacterLibraryGroup> Groups { get; set; }
    }

    public sealed class CharacterLibraryMissingReference
    {
        public string ReferenceId { get; set; }
        public string ProjectPath { get; set; }
        public bool IsGroup { get; set; }
        public string Reason { get; set; }
    }

    public sealed class CharacterLibraryCatalog
    {
        private string lastHash;
        private DateTime lastWriteUtc;
        private CharacterLibraryDocument document;

        public CharacterLibraryCatalog(string path)
        {
            Path = System.IO.Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
        }

        public string Path { get; }
        public CharacterLibraryDocument Document => document;

        public CharacterLibraryStatus Refresh(bool force = false)
        {
            var status = new CharacterLibraryStatus { Path = Path, Exists = File.Exists(Path) };
            if (!status.Exists)
            {
                document = new CharacterLibraryDocument();
                lastHash = null;
                return status;
            }
            var info = new FileInfo(Path);
            status.LastWriteUtc = info.LastWriteTimeUtc;
            var hash = Hash(Path);
            if (force || document == null || !string.Equals(hash, lastHash, StringComparison.Ordinal) || info.LastWriteTimeUtc != lastWriteUtc)
            {
                try { document = CharacterLibraryCodec.Read(Path); }
                catch (Exception ex) { status.Error = ex.Message; status.ContentHash = hash; return status; }
                lastHash = hash;
                lastWriteUtc = info.LastWriteTimeUtc;
            }
            status.IsValid = document != null;
            status.CharacterCount = document?.Characters.Count ?? 0;
            status.GroupCount = document?.Groups.Count ?? 0;
            status.ContentHash = lastHash;
            return status;
        }

        public CharacterLibrarySearchResult Search(string query)
        {
            if (document == null) Refresh();
            query = query?.Trim();
            if (string.IsNullOrWhiteSpace(query)) return new CharacterLibrarySearchResult { Characters = document.Characters, Groups = document.Groups };
            var characters = document.Characters.Where(record => Contains(record.Id, query) || Contains(record.Name, query) || Contains(record.DefName, query) || Contains(record.RaceDefName, query) || Contains(record.PawnKindDefName, query) || Contains(record.SourceMod, query) || record.RequiredMods.Any(mod => Contains(mod, query))).ToList();
            var groups = document.Groups.Where(group => Contains(group.Id, query) || Contains(group.Name, query) || group.Members.Any(member => Contains(member.CharacterId, query) || Contains(member.DefName, query))).ToList();
            return new CharacterLibrarySearchResult { Characters = characters, Groups = groups };
        }

        public IReadOnlyList<CharacterLibraryMissingReference> FindMissingReferences(IEnumerable<CharacterLibraryReference> references)
        {
            if (document == null) Refresh();
            var result = new List<CharacterLibraryMissingReference>();
            foreach (var reference in references ?? Enumerable.Empty<CharacterLibraryReference>())
            {
                if (!string.Equals(System.IO.Path.GetFullPath(reference.ResolvedDirectory), System.IO.Path.GetDirectoryName(Path), StringComparison.OrdinalIgnoreCase)) continue;
                if (reference.IsGroup)
                {
                    if (!document.Groups.Any(group => string.Equals(group.Id, reference.GroupId, StringComparison.OrdinalIgnoreCase))) result.Add(new CharacterLibraryMissingReference { ReferenceId = reference.GroupId, ProjectPath = reference.OriginalProject, IsGroup = true, Reason = "角色组已删除" });
                }
                else if (!document.Characters.Any(record => string.Equals(record.Id, reference.RecordId, StringComparison.OrdinalIgnoreCase))) result.Add(new CharacterLibraryMissingReference { ReferenceId = reference.RecordId, ProjectPath = reference.OriginalProject, IsGroup = false, Reason = "角色已删除" });
            }
            return result;
        }

        public int DeleteMany(IEnumerable<string> ids, IEnumerable<string> groupIds)
        {
            if (document == null) Refresh();
            var characterIds = new HashSet<string>(ids ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var groups = new HashSet<string>(groupIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var store = new CharacterLibraryStore(Path);
            var removed = store.Document.Characters.RemoveAll(record => characterIds.Contains(record.Id));
            removed += store.Document.Groups.RemoveAll(group => groups.Contains(group.Id));
            if (removed > 0) { store.Save(); document = store.Document; lastHash = null; }
            return removed;
        }

        private static bool Contains(string value, string query) => !string.IsNullOrWhiteSpace(value) && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        private static string Hash(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }
    }
}
