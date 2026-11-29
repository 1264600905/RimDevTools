using LogSyncMod.AutoTest.Scenarios;

internal static class CharacterLibraryCatalogTests
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "LogSyncCharacterCatalogTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = CharacterLibraryFile.PathForDirectory(root);
        try
        {
            var store = new CharacterLibraryStore(path);
            var character = store.AddTemplate(new CharacterLibraryRecord
            {
                DefName = "Milira_Colonist", CharacterEditorData = "catalog-data", RaceDefName = "Milira", PawnKindDefName = "Colonist",
                SourceMod = "Milira", RequiredMods = new List<string> { "Milira" }, Uuid = CharacterLibraryFile.NewUuid()
            });
            character.Id = CharacterLibraryFile.ReadableId(character.DefName, character.Uuid);
            character.Fingerprint = CharacterLibraryCodec.Fingerprint(character);
            store.Save();
            var catalog = new CharacterLibraryCatalog(path);
            var status = catalog.Refresh(true);
            check(status.IsValid && status.CharacterCount == 1 && status.GroupCount == 0 && !string.IsNullOrWhiteSpace(status.ContentHash), "catalog refresh reports valid counts and content hash");
            check(catalog.Search("milira").Characters.Count == 1 && catalog.Search("missing").Characters.Count == 0, "character catalog search covers IDs, DefNames and mods");
            var missing = catalog.FindMissingReferences(new[]
            {
                CharacterLibraryReferenceResolver.ForRecord(Path.Combine(root, "scene.xml"), root, character.Id),
                new CharacterLibraryReference { ResolvedDirectory = root, RecordId = "deleted-id", OriginalProject = "project" }
            });
            check(missing.Count == 1 && missing[0].ReferenceId == "deleted-id" && !missing[0].IsGroup, "catalog preserves deleted character references as explicit diagnostics");
            var oldHash = status.ContentHash;
            File.WriteAllText(path, CharacterLibraryCodec.Serialize(catalog.Document).Replace("catalog-data", "changed-data"));
            var changed = catalog.Refresh();
            check(changed.IsValid && changed.ContentHash != oldHash && catalog.Document.Characters[0].CharacterEditorData == "changed-data", "catalog detects external file changes by hash without per-frame reloads");
            check(catalog.DeleteMany(new[] { character.Id }, Array.Empty<string>()) == 1 && CharacterLibraryCodec.Read(path).Characters.Count == 0, "catalog batch deletion updates one atomic library file");
            check(CharacterLibraryStore.IsProjectDefault(CharacterLibraryFile.DefaultPath(root), root), "default character library path is project isolated");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
