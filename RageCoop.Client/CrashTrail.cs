using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;

namespace RageCoop.Client
{
    /// <summary>
    /// When the game crashes, the log misses the last second. This keeps the latest actions in a file that is
    /// mapped into memory, which survives, and turns them into a readable report on the next start.
    /// </summary>
    internal static class CrashTrail
    {
        internal enum Stage { None = 0, Seat, Projectiles, Ped, Vehicle, Doors, Story, Done }

        private const int Notes = 200, NoteSize = 160, Header = 64, KeepReports = 5;
        private const int Running = 0, Count = 4, At = 8, ID = 12, Model = 16;
        private static MemoryMappedFile _file;
        private static MemoryMappedViewAccessor _view;
        private static int _count;
        private static readonly byte[] _buffer = new byte[NoteSize];

        public static void Open(string directory)
        {
            try
            {
                var path = Path.Combine(directory, "CrashTrail.bin");
                var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
                _file = MemoryMappedFile.CreateFromFile(stream, null, Header + Notes * NoteSize, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
                _view = _file.CreateViewAccessor();
                if (_view.ReadInt32(Running) == 1) { Report(directory); }
                _view.Write(Running, 0);
            }
            catch (Exception ex) { _view = null; Main.Logger.Error("Could not open the crash trail", ex); }
        }

        /// <summary>Connected to a server. Ending without <see cref="Stop"/> is worth a report.</summary>
        public static void Start()
        {
            if (_view == null) { return; }
            lock (_buffer) { _count = 0; _view.Write(Count, 0); }
            Enter(Stage.None);
            _view.Write(Running, 1);
            Note("Connected");
        }
        public static void Stop() => _view?.Write(Running, 0);

        /// <summary>What the mod is working on this moment. Called a lot, so no text.</summary>
        public static void Enter(Stage stage, int id = 0, int model = 0)
        {
            if (_view == null) { return; }
            _view.Write(At, (int)stage);
            _view.Write(ID, id);
            _view.Write(Model, model);
        }

        public static void Note(string text)
        {
            if (_view == null) { return; }
            lock (_buffer)
            {
                Array.Clear(_buffer, 0, NoteSize);
                text = DateTime.Now.ToString("HH:mm:ss.fff ") + text;
                if (text.Length > NoteSize / 2) { text = text.Substring(0, NoteSize / 2); }
                Encoding.UTF8.GetBytes(text, 0, text.Length, _buffer, 0);
                _view.WriteArray(Header + _count % Notes * NoteSize, _buffer, 0, NoteSize);
                _view.Write(Count, ++_count);
            }
        }

        private static void Report(string directory)
        {
            var count = _view.ReadInt32(Count);
            var stage = (Stage)_view.ReadInt32(At);
            var sb = new StringBuilder();
            sb.AppendLine("The game ended while connected: it crashed, or it was closed without disconnecting first.");
            sb.AppendLine(stage == Stage.Done || stage == Stage.None ? "The mod wasn't doing anything at that moment."
                : $"The mod was working on: {stage}, ID {_view.ReadInt32(ID)}, model 0x{_view.ReadInt32(Model):X8}");
            sb.AppendLine("Latest actions, newest last:");
            for (int i = Math.Max(0, count - Notes); i < count; i++)
            {
                var b = new byte[NoteSize];
                _view.ReadArray(Header + i % Notes * NoteSize, b, 0, NoteSize);
                sb.AppendLine(Encoding.UTF8.GetString(b).TrimEnd('\0'));
            }
            var name = $"LastMoments-{DateTime.Now:yyyy-MM-dd-HHmmss}.txt";
            File.WriteAllText(Path.Combine(directory, name), sb.ToString());
            Main.Logger.Info("The game ended while connected last time, see " + name);
            foreach (var old in Directory.GetFiles(directory, "LastMoments-*.txt").OrderByDescending(x => x).Skip(KeepReports)) { File.Delete(old); }
        }
    }
}
