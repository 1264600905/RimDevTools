using LogSyncMod.AutoTest.Scenarios;
using System.Xml.Linq;

internal static class CharacterLibraryTests
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "LogSyncCharacterLibraryTests", Guid.NewGuid().ToString("N"));
        var path = CharacterLibraryFile.PathForDirectory(root);
        try
        {
            var store = new CharacterLibraryStore(path);
            check(store.Document.Characters.Count == 0 && !File.Exists(path), "opening a missing character library does not initialize it");

            var first = store.AddTemplate(Record("Milira_Colonist", "alpha"));
            var duplicate = store.AddTemplate(Record("Milira_Colonist", "alpha"));
            check(first.Id.StartsWith("Milira_Colonist_", StringComparison.Ordinal) && first.Uuid.Length == 32,
                "character templates receive readable stable IDs and UUIDs");
            check(ReferenceEquals(first, duplicate) && store.Document.Characters.Count == 1,
                "template export deduplicates identical Character Editor fingerprints");

            var loaded = CharacterLibraryCodec.Read(path);
            check(loaded.Characters.Single().CharacterEditorData == "alpha" && loaded.Characters.Single().RequiredMods.SequenceEqual(new[] { "milira" }),
                "character library XML round-trips source data and required mods");
            loaded.Characters[0].ObservedPawnXml = "<PawnTemplate><basePawnKind>Colonist</basePawnKind></PawnTemplate>";
            var observedRoundTrip = CharacterLibraryCodec.Read(path);
            check(observedRoundTrip.Characters.Single().ObservedPawnXml == null, "legacy character XML without observed details remains compatible");
            var observedPath = Path.Combine(root, "observed.xml");
            var formattedXml = CharacterLibraryCodec.Serialize(loaded);
            check(formattedXml.Contains(Environment.NewLine), "character library XML is indented for human inspection");
            File.WriteAllText(observedPath, formattedXml);
            check(CharacterLibraryCodec.Read(observedPath).Characters.Single().ObservedPawnXml.Contains("basePawnKind"), "captured observed Pawn details round-trip separately from Character Editor data");
            var special = Record("Special", "raw <tag> & ampersand \"quotes\" | separators ]]> tail");
            var specialXml = CharacterLibraryCodec.Serialize(new CharacterLibraryDocument { Characters = new List<CharacterLibraryRecord> { special } });
            check(specialXml.Contains("<![CDATA[raw <tag>") && specialXml.Contains("]]]]><![CDATA[> tail"), "Character Editor data is stored in CDATA, splitting embedded terminators safely");
            var specialPath = Path.Combine(root, "special.xml");
            File.WriteAllText(specialPath, specialXml);
            check(CharacterLibraryCodec.Read(specialPath).Characters.Single().CharacterEditorData == special.CharacterEditorData, "special Character Editor text survives XML parse without structure injection");

            var workbenchMember = new LogSyncMod.AutoTest.ArenaWorkbenchMember { Name = "library", CharacterLibraryId = first.Id, CharacterLibraryProjectPath = root };
            var copiedMember = LogSyncMod.AutoTest.ArenaWorkbench.Copy(workbenchMember);
            check(copiedMember.IsCharacterLibraryReference && copiedMember.CharacterLibraryId == first.Id && copiedMember.CharacterLibraryProjectPath == root,
                "workbench preserves read-only character library references without copying editor data");
            var groupMember = new LogSyncMod.AutoTest.ArenaWorkbenchMember { Name = "group", CharacterLibraryGroupId = "group_reference", CharacterLibraryProjectPath = root };
            check(groupMember.IsCharacterLibraryGroupReference && groupMember.IsCharacterLibraryReference, "workbench distinguishes indivisible character group references");

            var group = store.AddGroup("Captured Team", new[] { first, Record("Milira_Colonist", "beta") });
            var secondGroup = store.AddGroup("Captured Team", new[] { first, Record("Milira_Colonist", "beta") });
            check(group.Members.Select(member => member.Order).SequenceEqual(new[] { 0, 1 }) && store.Document.Groups.Count == 2,
                "combat group exports preserve member order and never deduplicate repeated groups");
            var groupRoundTrip = CharacterLibraryCodec.Read(path).Groups.Single(item => item.Uuid == group.Uuid);
            check(groupRoundTrip.Members[0].CharacterId == first.Id && groupRoundTrip.Members[1].Order == 1 && groupRoundTrip.Members[1].CharacterEditorData == "beta",
                "combat group XML round-trips frozen member data, IDs and order");
            check(store.DeleteGroup(group.Id) && store.Document.Characters.Count == 1 && store.Document.Groups.Count == 1,
                "deleting a group does not delete its independent character records");

            var nestedScene = Path.Combine(root, "project", "Scenes", "arena.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(nestedScene));
            var projectData = Path.Combine(root, "project", ".tools", "ProjectData");
            Directory.CreateDirectory(projectData);
            File.Copy(path, Path.Combine(projectData, CharacterLibraryFile.FileName));
            check(CharacterLibraryReferenceResolver.ResolveDirectory(nestedScene, null) == projectData,
                "character library references resolve the nearest project data within three parent levels");
            var templateReference = XElement.Parse("<PawnGroup id='character' template='" + first.Id + "' project='..' count='1'/>");
            var resolvedCharacters = CharacterLibraryRosterResolver.ResolvePawnGroup(templateReference, nestedScene);
            check(resolvedCharacters.Count == 1 && resolvedCharacters[0].RecordId == first.Id && resolvedCharacters[0].LibraryHash.Length == 64,
                "character template XML references freeze the resolved project library and record hash");
            var groupReference = XElement.Parse("<PawnGroup id='group' characterGroup='" + secondGroup.Id + "' project='..' count='1'/>");
            var resolvedGroup = CharacterLibraryRosterResolver.ResolvePawnGroup(groupReference, nestedScene);
            check(resolvedGroup.Count == 2 && resolvedGroup[0].Order == 0 && resolvedGroup[1].Order == 1 && resolvedGroup.All(member => member.GroupId == secondGroup.Id),
                "character group XML references freeze the complete ordered group without random expansion");
            var arenaXml = "<ArenaSuite schemaVersion='1' id='characters'><Tournament id='main'><testDefName>CharacterLibraryArena</testDefName><Scene type='mainMap' sizeX='100' sizeZ='100'/><Roster mode='count' count='1'/><Entrants><Entrant id='library' template='" + first.Id + "' project='..'/><Entrant id='native' pawnKind='Wolf_Timber'/></Entrants><Battle/></Tournament></ArenaSuite>";
            var arenaInput = new ScenarioInput { Path = nestedScene, Xml = arenaXml };
            var arena = ArenaLoader.Compile(new[] { arenaInput }, new[] { "CharacterLibraryArena" }).Tournaments.Single();
            check(arena.Entrants[0].CharacterLibraryMembers.Single().RecordUuid == first.Uuid && arena.Entrants[0].PawnKind == "Colonist",
                "arena entrant accepts a frozen character library record as its roster source");
            var mixedArenaXml = "<ArenaSuite schemaVersion='1' id='mixed-characters'><Templates><PawnTemplate id='xmlGunner'><basePawnKind>Colonist</basePawnKind></PawnTemplate></Templates><Tournament id='main'><testDefName>MixedCharacterArena</testDefName><Scene type='mainMap' sizeX='100' sizeZ='100'/><Roster mode='count' count='1'/><Entrants><Entrant id='mixed'><Members><Member id='xml' xmlTemplate='xmlGunner'/><Member id='library' characterTemplate='" + first.Id + "' project='..'/><Member id='kind' pawnKind='Wolf_Timber' count='2'/></Members></Entrant><Entrant id='native' pawnKind='Rat'/></Entrants><Battle/></Tournament></ArenaSuite>";
            var mixedArena = ArenaLoader.Compile(new[] { new ScenarioInput { Path = nestedScene, Xml = mixedArenaXml } }, new[] { "MixedCharacterArena" }).Tournaments.Single();
            check(mixedArena.Entrants[0].IsMixed && mixedArena.Entrants[0].Members.Count == 3 && mixedArena.Entrants[0].Count == 4
                && mixedArena.Entrants[0].Members[1].CharacterLibraryMembers.Single().RecordUuid == first.Uuid,
                "arena entrant accepts an XML preset, a character library role and a PawnKind role in one mixed team");
            check(Throws<ScenarioConfigurationException>(() => CharacterLibraryRosterResolver.ResolvePawnGroup(XElement.Parse("<PawnGroup id='bad' template='x' characterGroup='y'/>"), nestedScene)),
                "character XML rejects ambiguous template and characterGroup sources");

            var invalid = CharacterLibraryCodec.Serialize(loaded).Replace("uuid=\"" + first.Uuid + "\"", "uuid=\"duplicate\"");
            File.WriteAllText(path, invalid);
            check(CharacterLibraryCodec.Read(path).Characters.Count == 1, "valid library remains readable after an unrelated identity value changes");

            var duplicateIds = new CharacterLibraryDocument { Characters = new List<CharacterLibraryRecord> { Record("One", "one"), Record("Two", "two") } };
            duplicateIds.Characters[0].Uuid = "same";
            duplicateIds.Characters[1].Uuid = "same";
            duplicateIds.Characters[0].Id = "One_same";
            duplicateIds.Characters[1].Id = "Two_same";
            check(Throws<InvalidDataException>(() => CharacterLibraryCodec.Serialize(duplicateIds)),
                "duplicate UUIDs block character library serialization");

            File.WriteAllText(path, "<CharacterLibrary schemaVersion='999' />");
            check(Throws<InvalidDataException>(() => new CharacterLibraryStore(path)),
                "invalid library schema is rejected without replacing the source file");
            check(File.ReadAllText(path).Contains("schemaVersion='999'"), "invalid library source is preserved");

            check(CharacterLibraryFile.ReadableId("../unsafe", "uuid") == "unsafe_uuid",
                "readable character IDs normalize unsafe DefName characters");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }


    private static CharacterLibraryRecord Record(string defName, string data)
    {
        var record = new CharacterLibraryRecord
        {
            DefName = defName, CharacterEditorData = data, RaceDefName = "Human", PawnKindDefName = "Colonist",
            SourceMod = "milira", RequiredMods = new List<string> { "milira" }, CapturedUtc = DateTime.UtcNow.ToString("O")
        };
        record.Uuid = CharacterLibraryFile.NewUuid();
        record.Id = CharacterLibraryFile.ReadableId(defName, record.Uuid);
        record.Fingerprint = CharacterLibraryCodec.Fingerprint(record);
        return record;
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }
}
