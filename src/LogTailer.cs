using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PoeChatNotifier
{
    /// <summary>
    /// Identity of the file currently being tailed. On NTFS the (volume serial, file index) pair
    /// is the only reliable way to tell "same file, appended" from "file deleted and recreated",
    /// because creation time survives recreation thanks to NTFS file tunneling (build.md §12.3).
    /// </summary>
    public struct FileIdentity : IEquatable<FileIdentity>
    {
        public uint VolumeSerial;
        public ulong Index;
        public bool Valid;

        public bool Equals(FileIdentity other)
        {
            return Valid && other.Valid && VolumeSerial == other.VolumeSerial && Index == other.Index;
        }

        public override bool Equals(object obj) { return obj is FileIdentity && Equals((FileIdentity)obj); }
        public override int GetHashCode() { return (int)(VolumeSerial ^ (uint)(Index >> 32) ^ (uint)Index); }
        public override string ToString() { return Valid ? VolumeSerial.ToString("X") + ":" + Index.ToString("X") : "(invalid)"; }
    }

    /// <summary>
    /// Tails a text file, emitting complete lines only.
    ///
    /// Contract (build.md §12):
    ///  - opened read-only with full sharing, so the game client is never blocked (§11.6)
    ///  - seeks to end on (re)open, so launch never replays history as a burst of sounds
    ///  - buffers partial lines; the client buffers writes, so a poll can land mid-line (§12.2)
    ///  - reads as UTF-8 and splits on '\n' only — never on a byte count, which could cut a
    ///    multi-byte character
    ///  - detects truncation AND replacement (§12.3)
    ///  - never throws; records the error and keeps going
    /// </summary>
    public sealed class LogTailer : IDisposable
    {
        private const int MaxLineBytes = 1 << 20; // sanity guard against a pathological "line"

        private readonly string _path;

        private FileStream _stream;
        private long _offset;              // byte position we have consumed
        private FileIdentity _identity;
        private readonly StringBuilder _partial = new StringBuilder();
        private byte[] _buffer = new byte[64 * 1024];

        public string LastError { get; private set; }
        public long TotalBytesRead { get; private set; }
        public long ReopenCount { get; private set; }
        public long ReplacementCount { get; private set; }
        public long TruncationCount { get; private set; }
        public bool IsOpen { get { return _stream != null; } }

        public LogTailer(string path)
        {
            _path = path;
        }

        public string Path { get { return _path; } }

        /// <summary>
        /// Open (or re-open) the file at the path and seek to the end of it.
        /// Passing startAtEnd=false is for tests that want replay from the beginning.
        /// </summary>
        public bool Open(bool startAtEnd)
        {
            Close();
            LastError = null;
            try
            {
                // FileShare.ReadWrite | Delete: the client holds the file open for writing, and may
                // delete/recreate it. Sharing delete lets us keep a handle across replacement.
                _stream = new FileStream(_path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None);

                _identity = ReadIdentity(_stream);
                if (startAtEnd)
                {
                    _stream.Seek(0, SeekOrigin.End);
                    _offset = _stream.Length;
                }
                else
                {
                    _stream.Seek(0, SeekOrigin.Begin);
                    _offset = 0;
                }
                _partial.Length = 0;
                return true;
            }
            catch (Exception ex)
            {
                LastError = Describe(ex);
                Close();
                return false;
            }
        }

        /// <summary>
        /// Poll once. Returns the complete lines that appeared since the last call (without
        /// terminators). Never throws.
        /// </summary>
        public string[] Poll()
        {
            if (_stream == null)
            {
                // Missing file is a normal condition (game not running yet). Keep retrying quietly:
                // when it appears we start at its end, never replaying history.
                if (!Open(true))
                {
                    return EmptyLines;
                }
            }

            try
            {
                if (NeedsReopen())
                {
                    bool startAtEnd = false; // a replacement/truncation should be replayed from 0
                    Close();
                    // Open at the *beginning* of the new file: it is brand-new content, and unlike a
                    // fresh start there is no burst of history to skip (§12.3 "refires").
                    if (!Open(startAtEnd)) return EmptyLines;
                    ReplacementCount++;
                    System.Threading.Interlocked.Increment(ref _reopenCountInternal);
                }

                long length = SafeLength();
                if (length < _offset)
                {
                    // Truncation: file shrank under us. Reset and replay from 0.
                    _stream.Seek(0, SeekOrigin.Begin);
                    _offset = 0;
                    _partial.Length = 0;
                    TruncationCount++;
                }

                long available = length - _offset;
                if (available <= 0)
                {
                    // Also drain anything the handle can see beyond the stat'd length (buffered writes).
                    available = Math.Max(0, _stream.Length - _offset);
                    if (available <= 0) return EmptyLines;
                }

                if (available > int.MaxValue) available = int.MaxValue;
                if (_buffer.Length < Math.Min(available, 1 << 20))
                {
                    _buffer = new byte[Math.Min(available, 1 << 20)];
                }

                var results = new System.Collections.Generic.List<string>();
                bool gotAny = false;

                while (true)
                {
                    int want = (int)Math.Min(_buffer.Length, available);
                    if (want <= 0) break;
                    int read;
                    try
                    {
                        read = _stream.Read(_buffer, 0, want);
                    }
                    catch (IOException)
                    {
                        // The handle may point at an unlinked file now; reopen on the next poll.
                        Close();
                        return ToArray(results);
                    }
                    if (read <= 0) break;
                    gotAny = true;
                    _offset += read;
                    TotalBytesRead += read;
                    available -= read;
                    AppendAndSplit(_buffer, read, results);
                    if (available <= 0) break;
                }

                if (!gotAny) return EmptyLines;
                return ToArray(results);
            }
            catch (Exception ex)
            {
                // §12.1.7: never throw. Record and carry on; next poll retries.
                LastError = Describe(ex);
                Close();
                return EmptyLines;
            }
        }

        private static readonly string[] EmptyLines = new string[0];
        private static string[] ToArray(System.Collections.Generic.List<string> l) { return l.Count == 0 ? EmptyLines : l.ToArray(); }

        private long _reopenCountInternal;

        private void AppendAndSplit(byte[] data, int count, System.Collections.Generic.List<string> outLines)
        {
            // Decode with a persistent Decoder so a multi-byte sequence split across two reads is
            // still decoded correctly (a partial UTF-8 char at the end of this read is held over).
            if (_decoder == null) _decoder = new UTF8Encoding(false, false).GetDecoder();
            if (_chars == null || _chars.Length < count + 4) _chars = new char[count * 2 + 8];

            int chars = _decoder.GetChars(data, 0, count, _chars, 0, false);
            for (int i = 0; i < chars; i++)
            {
                char ch = _chars[i];
                if (ch == '\n')
                {
                    if (_partial.Length > 0 && _partial[_partial.Length - 1] == '\r')
                        _partial.Length--;               // CRLF (§12.1.5)
                    outLines.Add(_partial.ToString());
                    _partial.Length = 0;
                }
                else
                {
                    if (_partial.Length >= MaxLineBytes) _partial.Length = 0; // pathological line guard
                    _partial.Append(ch);
                }
            }
        }

        private Decoder _decoder;
        private char[] _chars;

        /// <summary>
        /// §12.3 — the subtle part. Compare the identity of the file *at the path* (not the handle:
        /// an open handle keeps pointing at the unlinked original and keeps reporting its size).
        /// </summary>
        private bool NeedsReopen()
        {
            long handleLen = _stream.Length;

            long pathLen;
            FileIdentity pathId;
            if (!TryStatPath(out pathLen, out pathId))
            {
                // Path temporarily missing (mid-replacement). Force a reopen attempt next poll.
                return true;
            }

            if (pathId.Valid && _identity.Valid && !pathId.Equals(_identity))
                return true;                                  // replaced

            if (pathLen < _offset)
                return true;                                  // truncated

            if (pathLen != handleLen)
                return true;                                  // handle stale vs. path: replaced

            return false;
        }

        private long SafeLength()
        {
            try { return _stream.Length; } catch { return _offset; }
        }

        public bool TryStatPath(out long length, out FileIdentity id)
        {
            length = 0;
            id = new FileIdentity();
            try
            {
                using (var probe = new FileStream(_path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None))
                {
                    length = probe.Length;
                    id = ReadIdentity(probe);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public void Close()
        {
            if (_stream != null)
            {
                try { _stream.Dispose(); } catch { }
                _stream = null;
            }
        }

        public void Dispose()
        {
            Close();
        }

        // ---------------- Win32 file identity ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public long CreationTime;
            public long LastAccessTime;
            public long LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(IntPtr hFile, out BY_HANDLE_FILE_INFORMATION info);

        private static FileIdentity ReadIdentity(FileStream fs)
        {
            var id = new FileIdentity();
            try
            {
                BY_HANDLE_FILE_INFORMATION info;
                if (GetFileInformationByHandle(fs.SafeFileHandle.DangerousGetHandle(), out info))
                {
                    id.VolumeSerial = info.VolumeSerialNumber;
                    id.Index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                    id.Valid = true;
                }
            }
            catch
            {
                // Non-NTFS or restricted: degrade to size-based detection only.
            }
            return id;
        }

        private static string Describe(Exception ex)
        {
            if (ex is FileNotFoundException) return "log file not found";
            if (ex is DirectoryNotFoundException) return "log folder not found";
            if (ex is UnauthorizedAccessException) return "access denied";
            if (ex is IOException) return "file in use (" + ex.Message + ")";
            return ex.GetType().Name + ": " + ex.Message;
        }
    }
}
