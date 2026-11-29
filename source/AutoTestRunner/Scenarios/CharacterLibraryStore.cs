using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LogSyncMod.AutoTest.Scenarios
{
    public sealed class CharacterLibraryStore
    {
        public CharacterLibraryStore(string path)
        {
            Path = System.IO.Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            Document = CharacterLibraryCodec.Read(Path);
        }

        public string Path { get; }
        public CharacterLibraryDocument Document { get; private set; }

        public CharacterLibraryRecord AddTemplate(CharacterLibraryRecord record)
        {
            record.IsTemplate = true;
            record.Uuid = string.IsNullOrWhiteSpace(record.Uuid) ? CharacterLibraryFile.NewUuid() : record.Uuid;
            record.Id = string.IsNullOrWhiteSpace(record.Id) ? CharacterLibraryFile.ReadableId(record.DefName, record.Uuid) : record.Id;
            record.Fingerprint = string.IsNullOrWhiteSpace(record.Fingerprint) ? CharacterLibraryCodec.Fingerprint(record) : record.Fingerprint;
            record.Validate();
            var duplicate = Document.Characters.FirstOrDefault(existing => string.Equals(existing.Fingerprint, record.Fingerprint, StringComparison.OrdinalIgnoreCase));
            if (duplicate != null) return duplicate;
            Document.Characters.Add(record);
            Save();
            return record;
        }

        public bool Delete(string id)
        {
            var record = Document.Characters.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (record == null) return false;
            Document.Characters.Remove(record);
            Save();
            return true;
        }

        public void Save()
        {
            Document.UpdatedUtc = DateTime.UtcNow.ToString("O");
            var xml = CharacterLibraryCodec.Serialize(Document);
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidDataException("Character library directory is missing.");
            Directory.CreateDirectory(directory);
            var temp = Path + ".tmp";
            try
            {
                File.WriteAllText(temp, xml, new System.Text.UTF8Encoding(false));
                using (var reader = new System.Xml.XmlTextReader(temp) { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null }) { while (reader.Read()) { } }
                File.Move(temp, Path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
