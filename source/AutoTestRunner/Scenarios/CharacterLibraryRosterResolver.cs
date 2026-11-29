using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace LogSyncMod.AutoTest.Scenarios
{
    public sealed class CharacterLibraryRosterMember
    {
        public string LibraryPath { get; set; }
        public string LibraryHash { get; set; }
        public string RecordId { get; set; }
        public string RecordUuid { get; set; }
        public string Name { get; set; }
        public string GroupId { get; set; }
        public string GroupUuid { get; set; }
        public string GroupName { get; set; }
        public int Order { get; set; }
        public string DefName { get; set; }
        public string RaceDefName { get; set; }
        public string PawnKindDefName { get; set; }
        public string CharacterEditorData { get; set; }
        public string CharacterEditorDataHash { get; set; }
        public List<string> RequiredMods { get; set; } = new List<string>();
        public string SourceKind => string.IsNullOrWhiteSpace(GroupId) ? "character" : "characterGroup";
    }

    public static class CharacterLibraryRosterResolver
    {
        public static void ApplyToRoster(ResolvedCombatRoster roster, IEnumerable<CharacterLibraryRosterMember> members)
        {
            var frozen = (members ?? Enumerable.Empty<CharacterLibraryRosterMember>()).OrderBy(member => member.Order).ToList();
            if (frozen.Count == 0 || frozen.Count > CombatRoster.MaxTeamMembers) throw new ScenarioConfigurationException("角色库 roster 必须包含 1..200 名冻结成员");
            roster.Source = "characterLibrary";
            roster.GenerationPolicy = "characterLibraryFrozen";
            roster.CharacterLibraryPath = frozen[0].LibraryPath;
            roster.CharacterLibraryHash = frozen[0].LibraryHash;
            roster.CharacterLibraryMembers = frozen;
            roster.ResolvedCount = frozen.Count;
            roster.PawnKind = frozen[0].PawnKindDefName ?? frozen[0].DefName;
            var repeatedTemplate = frozen.All(member => member.RecordUuid == frozen[0].RecordUuid && member.GroupId == null);
            roster.DisplayName = frozen[0].GroupName ?? (frozen.Count == 1 || repeatedTemplate ? frozen[0].Name : null) ?? frozen[0].RecordId;
            roster.Members = frozen.Select((member, index) => new ResolvedSquadMember
            {
                PawnKind = member.PawnKindDefName ?? member.DefName,
                CharacterLibraryPath = member.LibraryPath,
                CharacterLibraryHash = member.LibraryHash,
                CharacterRecordId = member.RecordId,
                CharacterRecordUuid = member.RecordUuid,
                CharacterName = member.Name ?? member.RecordId,
                CharacterGroupId = member.GroupId,
                CharacterGroupUuid = member.GroupUuid,
                CharacterGroupName = member.GroupName,
                CharacterGroupOrder = member.Order,
                CharacterEditorData = member.CharacterEditorData,
                CharacterEditorDataHash = member.CharacterEditorDataHash,
                CharacterRequiredMods = new List<string>(member.RequiredMods),
                ConfigurationId = member.RecordId
            }).ToList();
        }

        public static List<CharacterLibraryRosterMember> RepeatTemplate(CharacterLibraryRosterMember source, int count)
        {
            if (source == null || count < 1 || count > CombatRoster.MaxTeamMembers) throw new ScenarioConfigurationException("Character library template count must be 1..200");
            return Enumerable.Range(0, count).Select(index => new CharacterLibraryRosterMember
            {
                LibraryPath = source.LibraryPath,
                LibraryHash = source.LibraryHash,
                RecordId = source.RecordId,
                RecordUuid = source.RecordUuid,
                Name = source.Name,
                DefName = source.DefName,
                RaceDefName = source.RaceDefName,
                PawnKindDefName = source.PawnKindDefName,
                CharacterEditorData = source.CharacterEditorData,
                CharacterEditorDataHash = source.CharacterEditorDataHash,
                RequiredMods = new List<string>(source.RequiredMods),
                Order = index
            }).ToList();
        }

        public static List<CharacterLibraryRosterMember> ResolvePawnGroup(XElement actor, string scenePath)
        {
            if (actor == null || actor.Name != "PawnGroup") throw new ArgumentException("Character library source must be a PawnGroup.", nameof(actor));
            var template = (string)actor.Attribute("template");
            var groupId = (string)actor.Attribute("characterGroup");
            var project = (string)actor.Attribute("project");
            if (string.IsNullOrWhiteSpace(template) == string.IsNullOrWhiteSpace(groupId)) throw Error(actor, "角色库 PawnGroup 必须且只能指定 template 或 characterGroup");
            if (groupId != null && actor.Attribute("count") != null && ScenarioLoader.I(actor, "count") < 1) throw Error(actor, "战斗组引用 count 必须为正数；组内成员数量由清单冻结");
            if (template != null && actor.Attribute("count") != null && (ScenarioLoader.I(actor, "count") < 1 || ScenarioLoader.I(actor, "count") > CombatRoster.MaxTeamMembers)) throw Error(actor, "角色库单角色 count 必须为 1..200");
            if (string.IsNullOrWhiteSpace(scenePath)) throw Error(actor, "角色库引用缺少场景路径，无法解析 project");
            var directory = CharacterLibraryReferenceResolver.ResolveDirectory(scenePath, project);
            var path = CharacterLibraryFile.PathForDirectory(directory);
            CharacterLibraryDocument document;
            try { document = CharacterLibraryCodec.Read(path); }
            catch (InvalidDataException ex) { throw new ScenarioConfigurationException("CHARACTER_LIBRARY_XML_INVALID: " + ex.Message, "CHARACTER_LIBRARY_XML_INVALID"); }
            var hash = Hash(path);
            if (!string.IsNullOrWhiteSpace(template))
            {
                var record = document.Characters.FirstOrDefault(item => string.Equals(item.Id, template, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Uuid, template, StringComparison.OrdinalIgnoreCase));
                if (record == null)
                {
                    var normalized = template.Trim();
                    var debug = string.Join(",", document.Characters.Take(8).Select(item => item.Id));
                    throw new ScenarioConfigurationException("CHARACTER_LIBRARY_RECORD_MISSING: " + normalized + " at " + path + " available=" + debug, "CHARACTER_LIBRARY_RECORD_MISSING") { ElementPath = actor.Name.LocalName };
                }
                return new List<CharacterLibraryRosterMember> { Member(record, path, hash, null, null, 0) };
            }
            var group = document.Groups.FirstOrDefault(item => string.Equals(item.Id, groupId, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Uuid, groupId, StringComparison.OrdinalIgnoreCase));
            if (group == null) throw new ScenarioConfigurationException("CHARACTER_LIBRARY_GROUP_MISSING: " + groupId + " at " + path, "CHARACTER_LIBRARY_GROUP_MISSING") { ElementPath = actor.Name.LocalName };
            return group.Members.OrderBy(item => item.Order).Select(item => Member(item, group, document, path, hash)).ToList();
        }

        public static void ValidatePawnGroup(XElement actor, string scenePath)
        {
            if (actor == null) return;
            var hasTemplate = actor.Attribute("template") != null;
            var hasGroup = actor.Attribute("characterGroup") != null;
            var hasProject = actor.Attribute("project") != null;
            if (hasProject && !hasTemplate && !hasGroup) throw Error(actor, "project 只能与角色库 template 或 characterGroup 一起使用");
            if (hasGroup || hasTemplate && hasProject) ResolvePawnGroup(actor, scenePath);
        }

        private static CharacterLibraryRosterMember Member(CharacterLibraryRecord record, string path, string hash, string groupId, string groupUuid, int order)
            => new CharacterLibraryRosterMember { LibraryPath = path, LibraryHash = hash, RecordId = record.Id, RecordUuid = record.Uuid, Name = record.Name ?? record.Id, GroupId = groupId, GroupUuid = groupUuid, Order = order, DefName = record.DefName, RaceDefName = record.RaceDefName, PawnKindDefName = record.PawnKindDefName, CharacterEditorData = record.CharacterEditorData, CharacterEditorDataHash = DataHash(record.CharacterEditorData), RequiredMods = new List<string>(record.RequiredMods) };

        private static CharacterLibraryRosterMember Member(CharacterLibraryGroupMember member, CharacterLibraryGroup group, CharacterLibraryDocument document, string path, string hash)
        {
            var record = document.Characters.FirstOrDefault(item => item.Uuid == member.CharacterUuid || item.Id == member.CharacterId);
            return new CharacterLibraryRosterMember { LibraryPath = path, LibraryHash = hash, RecordId = member.CharacterId, RecordUuid = member.CharacterUuid, Name = member.Name ?? record?.Name ?? CharacterEditorName(member.CharacterEditorData) ?? member.CharacterId, GroupId = group.Id, GroupUuid = group.Uuid, GroupName = group.Name ?? group.Id, Order = member.Order, DefName = member.DefName, CharacterEditorData = member.CharacterEditorData, CharacterEditorDataHash = DataHash(member.CharacterEditorData), RequiredMods = new List<string>(member.RequiredMods) };
        }

        private static string CharacterEditorName(string data)
        {
            if (string.IsNullOrWhiteSpace(data)) return null;
            var name = data.Split('*')[0].Trim();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }

        private static string Hash(string path)
        { using var sha = SHA256.Create(); using var stream = File.OpenRead(path); return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant(); }
        private static string DataHash(string data)
        { using var sha = SHA256.Create(); return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(data ?? string.Empty))).ToLowerInvariant(); }
        private static ScenarioConfigurationException Error(XElement node, string message) => new ScenarioConfigurationException(message) { ElementPath = node?.Name.LocalName };
    }
}
