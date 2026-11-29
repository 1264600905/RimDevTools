using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LogSyncMod.AutoTest.Scenarios
{
    public static class CharacterLibraryFile
    {
        public const string FileName = "LogSyncMod.CharacterLibrary.xml";
        public const int CurrentSchemaVersion = 1;
        public const int MaxRecordCount = 10000;
        public const int MaxCharacterDataLength = 4 * 1024 * 1024;
        public const long MaxFileLength = 64L * 1024 * 1024;

        public static string DefaultPath(string projectRoot)
        {
            if (string.IsNullOrWhiteSpace(projectRoot)) throw new ArgumentException("Project root is required.", nameof(projectRoot));
            return Path.Combine(Path.GetFullPath(projectRoot), ".tools", "ProjectData", FileName);
        }

        public static string PathForDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Library directory is required.", nameof(directory));
            return Path.Combine(Path.GetFullPath(directory), FileName);
        }

        public static string NormalizeId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A stable id is required.", nameof(value));
            var result = new string(value.Trim().Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
            if (result.Length == 0) throw new ArgumentException("A stable id must contain letters or digits.", nameof(value));
            return result;
        }

        public static string NewUuid() => Guid.NewGuid().ToString("N").ToLowerInvariant();

        public static string ReadableId(string defName, string uuid)
            => NormalizeId(string.IsNullOrWhiteSpace(defName) ? "Character" : defName) + "_" + NormalizeId(uuid);
    }

    public sealed class CharacterLibraryRecord
    {
        public string Id { get; set; }
        public string Uuid { get; set; }
        public string DefName { get; set; }
        public string Name { get; set; }
        public string RaceDefName { get; set; }
        public string PawnKindDefName { get; set; }
        public string SourceMod { get; set; }
        public List<string> RequiredMods { get; set; } = new List<string>();
        public string CapturedUtc { get; set; }
        public string CharacterEditorData { get; set; }
        public string ObservedPawnXml { get; set; }
        public string Fingerprint { get; set; }
        public bool IsTemplate { get; set; } = true;

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Uuid)) throw new InvalidDataException("Character record id and UUID are required.");
            if (string.IsNullOrWhiteSpace(DefName)) throw new InvalidDataException("Character record DefName is required: " + Id);
            if (string.IsNullOrWhiteSpace(CharacterEditorData) || CharacterEditorData.Length > CharacterLibraryFile.MaxCharacterDataLength) throw new InvalidDataException("Character Editor data is missing or too large: " + Id);
            if (RequiredMods == null || RequiredMods.Count > 512 || RequiredMods.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Character record requiredMods are invalid: " + Id);
            if (string.IsNullOrWhiteSpace(Fingerprint)) throw new InvalidDataException("Character record fingerprint is required: " + Id);
        }
    }

    public sealed class CharacterLibraryGroupMember
    {
        public string CharacterId { get; set; }
        public string CharacterUuid { get; set; }
        public string DefName { get; set; }
        public string Name { get; set; }
        public string CharacterEditorData { get; set; }
        public List<string> RequiredMods { get; set; } = new List<string>();
        public int Order { get; set; }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(CharacterId) || string.IsNullOrWhiteSpace(CharacterUuid)) throw new InvalidDataException("Character group member reference is incomplete.");
            if (Order < 0) throw new InvalidDataException("Character group member order cannot be negative.");
            if (string.IsNullOrWhiteSpace(DefName) || string.IsNullOrWhiteSpace(CharacterEditorData) || CharacterEditorData.Length > CharacterLibraryFile.MaxCharacterDataLength)
                throw new InvalidDataException("Character group member data is missing or too large: " + CharacterId);
            if (RequiredMods == null || RequiredMods.Count > 512 || RequiredMods.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Character group member requiredMods are invalid.");
        }
    }

    public sealed class CharacterLibraryGroup
    {
        public string Id { get; set; }
        public string Uuid { get; set; }
        public string Name { get; set; }
        public string CapturedUtc { get; set; }
        public List<CharacterLibraryGroupMember> Members { get; set; } = new List<CharacterLibraryGroupMember>();

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Uuid)) throw new InvalidDataException("Character group id and UUID are required.");
            if (Members == null || Members.Count == 0 || Members.Count > 200) throw new InvalidDataException("Character group must contain 1..200 members.");
            var orders = new HashSet<int>();
            foreach (var member in Members)
            {
                member.Validate();
                if (!orders.Add(member.Order)) throw new InvalidDataException("Character group member order is duplicated: " + member.Order);
            }
            if (orders.Count != Members.Count || orders.Min() != 0 || orders.Max() != Members.Count - 1) throw new InvalidDataException("Character group member order must be contiguous.");
        }
    }

    public sealed class CharacterLibraryDocument
    {
        public int SchemaVersion { get; set; } = CharacterLibraryFile.CurrentSchemaVersion;
        public string LibraryId { get; set; } = CharacterLibraryFile.NewUuid();
        public string UpdatedUtc { get; set; }
        public string ExportToolVersion { get; set; } = "LogSyncMod";
        public string CharacterEditorFormat { get; set; } = "unknown";
        public List<CharacterLibraryRecord> Characters { get; set; } = new List<CharacterLibraryRecord>();
        public List<CharacterLibraryGroup> Groups { get; set; } = new List<CharacterLibraryGroup>();

        public void Validate()
        {
            if (SchemaVersion != CharacterLibraryFile.CurrentSchemaVersion) throw new InvalidDataException("Unsupported character library schemaVersion: " + SchemaVersion);
            if (string.IsNullOrWhiteSpace(LibraryId)) throw new InvalidDataException("Character library libraryId is required.");
            if (Characters == null || Characters.Count > CharacterLibraryFile.MaxRecordCount) throw new InvalidDataException("Character library contains too many records.");
            foreach (var record in Characters) record.Validate();
            foreach (var group in Groups ?? new List<CharacterLibraryGroup>()) group.Validate();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var uuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in Characters)
            {
                if (!ids.Add(record.Id)) throw new InvalidDataException("Duplicate character id: " + record.Id);
                if (!uuids.Add(record.Uuid)) throw new InvalidDataException("Duplicate character UUID: " + record.Uuid);
            }
            var groupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groupUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in Groups ?? new List<CharacterLibraryGroup>())
            {
                if (!groupIds.Add(group.Id)) throw new InvalidDataException("Duplicate character group id: " + group.Id);
                if (!groupUuids.Add(group.Uuid)) throw new InvalidDataException("Duplicate character group UUID: " + group.Uuid);
            }
        }
    }

    public static class CharacterLibraryCodec
    {
        private static XElement TextElement(string name, string value)
        {
            value ??= string.Empty;
            var element = new XElement(name);
            var remaining = value;
            var delimiter = remaining.IndexOf("]]>", StringComparison.Ordinal);
            while (delimiter >= 0)
            {
                element.Add(new XCData(remaining.Substring(0, delimiter + 2)));
                remaining = remaining.Substring(delimiter + 2);
                delimiter = remaining.IndexOf("]]>", StringComparison.Ordinal);
            }
            element.Add(new XCData(remaining));
            return element;
        }

        public static CharacterLibraryDocument Read(string path)
        {
            if (!File.Exists(path)) return new CharacterLibraryDocument();
            var info = new FileInfo(path);
            if (info.Length > CharacterLibraryFile.MaxFileLength) throw new InvalidDataException("Character library exceeds 64 MiB: " + path);
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = CharacterLibraryFile.MaxFileLength });
            var root = XElement.Load(reader);
            if (root.Name != "CharacterLibrary") throw new InvalidDataException("Character library root must be CharacterLibrary: " + path);
            var document = new CharacterLibraryDocument
            {
                SchemaVersion = (int?)root.Attribute("schemaVersion") ?? 0,
                LibraryId = (string)root.Attribute("libraryId"),
                UpdatedUtc = (string)root.Attribute("updatedUtc"),
                ExportToolVersion = (string)root.Attribute("exportToolVersion") ?? "LogSyncMod",
                CharacterEditorFormat = (string)root.Attribute("characterEditorFormat") ?? "unknown"
            };
            foreach (var element in root.Element("Characters")?.Elements("Character") ?? Enumerable.Empty<XElement>())
            {
                var record = new CharacterLibraryRecord
                {
                    Id = (string)element.Attribute("id"), Uuid = (string)element.Attribute("uuid"),
                    DefName = (string)element.Attribute("defName"), Name = (string)element.Attribute("name"),
                    RaceDefName = (string)element.Attribute("race"), PawnKindDefName = (string)element.Attribute("pawnKind"),
                    SourceMod = (string)element.Attribute("sourceMod"), CapturedUtc = (string)element.Attribute("capturedUtc"),
                    Fingerprint = (string)element.Attribute("fingerprint"), IsTemplate = (bool?)element.Attribute("template") ?? true,
                    CharacterEditorData = element.Element("CharacterEditorData")?.Value,
                    ObservedPawnXml = element.Element("ObservedPawn")?.Value
                };
                record.RequiredMods = element.Element("RequiredMods")?.Elements("Mod").Select(mod => (string)mod.Attribute("id")).Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? new List<string>();
                document.Characters.Add(record);
            }
            foreach (var element in root.Element("Groups")?.Elements("Group") ?? Enumerable.Empty<XElement>())
            {
                var group = new CharacterLibraryGroup
                {
                    Id = (string)element.Attribute("id"), Uuid = (string)element.Attribute("uuid"),
                    Name = (string)element.Attribute("name"), CapturedUtc = (string)element.Attribute("capturedUtc")
                };
                foreach (var member in element.Element("Members")?.Elements("Member") ?? Enumerable.Empty<XElement>())
                {
                    var item = new CharacterLibraryGroupMember { CharacterId = (string)member.Attribute("id"), CharacterUuid = (string)member.Attribute("uuid"), DefName = (string)member.Attribute("defName"), Name = (string)member.Attribute("name"), Order = (int?)member.Attribute("order") ?? -1, CharacterEditorData = member.Element("CharacterEditorData")?.Value };
                    item.RequiredMods = member.Element("RequiredMods")?.Elements("Mod").Select(mod => (string)mod.Attribute("id")).Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? new List<string>();
                    group.Members.Add(item);
                }
                document.Groups.Add(group);
            }
            document.Validate();
            return document;
        }

        public static string Serialize(CharacterLibraryDocument document)
        {
            document.Validate();
            var root = new XElement("CharacterLibrary",
                new XAttribute("schemaVersion", document.SchemaVersion), new XAttribute("libraryId", document.LibraryId),
                new XAttribute("updatedUtc", document.UpdatedUtc ?? DateTime.UtcNow.ToString("O")),
                new XAttribute("exportToolVersion", document.ExportToolVersion ?? "LogSyncMod"),
                new XAttribute("characterEditorFormat", document.CharacterEditorFormat ?? "unknown"),
                new XElement("Characters", document.Characters.Select(record => new XElement("Character",
                    new XAttribute("id", record.Id), new XAttribute("uuid", record.Uuid), new XAttribute("defName", record.DefName),
                    string.IsNullOrWhiteSpace(record.Name) ? null : new XAttribute("name", record.Name),
                    string.IsNullOrWhiteSpace(record.RaceDefName) ? null : new XAttribute("race", record.RaceDefName),
                    string.IsNullOrWhiteSpace(record.PawnKindDefName) ? null : new XAttribute("pawnKind", record.PawnKindDefName),
                    string.IsNullOrWhiteSpace(record.SourceMod) ? null : new XAttribute("sourceMod", record.SourceMod),
                    string.IsNullOrWhiteSpace(record.CapturedUtc) ? null : new XAttribute("capturedUtc", record.CapturedUtc),
                    new XAttribute("fingerprint", record.Fingerprint), new XAttribute("template", record.IsTemplate),
                    new XElement("RequiredMods", record.RequiredMods.Select(mod => new XElement("Mod", new XAttribute("id", mod)))),
                    TextElement("CharacterEditorData", record.CharacterEditorData),
                    string.IsNullOrWhiteSpace(record.ObservedPawnXml) ? null : TextElement("ObservedPawn", record.ObservedPawnXml)))),
                new XElement("Groups", document.Groups.Select(group => new XElement("Group",
                    new XAttribute("id", group.Id), new XAttribute("uuid", group.Uuid),
                    string.IsNullOrWhiteSpace(group.Name) ? null : new XAttribute("name", group.Name),
                    string.IsNullOrWhiteSpace(group.CapturedUtc) ? null : new XAttribute("capturedUtc", group.CapturedUtc),
                    new XElement("Members", group.Members.OrderBy(member => member.Order).Select(member => new XElement("Member",
                        new XAttribute("id", member.CharacterId), new XAttribute("uuid", member.CharacterUuid), new XAttribute("defName", member.DefName), string.IsNullOrWhiteSpace(member.Name) ? null : new XAttribute("name", member.Name), new XAttribute("order", member.Order),
                        new XElement("RequiredMods", member.RequiredMods.Select(mod => new XElement("Mod", new XAttribute("id", mod)))),
                        TextElement("CharacterEditorData", member.CharacterEditorData))))))));
            return new XDocument(new XDeclaration("1.0", "utf-8", null), root).ToString(SaveOptions.None);
        }

        public static string Fingerprint(CharacterLibraryRecord record)
        {
            using var sha = SHA256.Create();
            var input = string.Join("\n", record.RaceDefName, record.PawnKindDefName, record.SourceMod,
                string.Join(",", record.RequiredMods ?? new List<string>()), record.CharacterEditorData ?? string.Empty);
            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
        }
    }
}
