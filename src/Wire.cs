using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RivalStations
{
    /// <summary>
    /// Wire message. Serialize with WireCodec.Encode, rebuild with WireCodec.Decode.
    /// "t" discriminates; unknown types are logged and dropped, never fatal.
    /// </summary>
    public class WireMsg
    {
        public string Type;      // "hello", "welcome", "summary", "directive", ...
        public string Json;      // full payload, serialized by caller
        public string From;      // server bookkeeping: connection label
        public DateTime ReceivedUtc = DateTime.UtcNow;
    }

    /// <summary>Frame codec: [u32 length LE][UTF-8 JSON]. Capped at 4 MiB.</summary>
    public static class WireCodec
    {
        public const int MaxFrameBytes = 4 * 1024 * 1024;

        public static byte[] Encode(string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[4 + body.Length];
            frame[0] = (byte)(body.Length & 0xFF);
            frame[1] = (byte)((body.Length >> 8) & 0xFF);
            frame[2] = (byte)((body.Length >> 16) & 0xFF);
            frame[3] = (byte)((body.Length >> 24) & 0xFF);
            Buffer.BlockCopy(body, 0, frame, 4, body.Length);
            return frame;
        }

        /// <summary>Reads one frame from the stream. Returns null on clean EOF.</summary>
        public static string ReadFrame(NetworkStream stream, CancellationToken ct)
        {
            byte[] lenBuf = new byte[4];
            if (!ReadExactly(stream, lenBuf, 0, 4, ct)) return null;
            int len = lenBuf[0] | (lenBuf[1] << 8) | (lenBuf[2] << 16) | (lenBuf[3] << 24);
            if (len <= 0 || len > MaxFrameBytes)
                throw new IOException($"bad frame length {len}");
            byte[] body = new byte[len];
            if (!ReadExactly(stream, body, 0, len, ct)) return null;
            return Encoding.UTF8.GetString(body);
        }

        private static bool ReadExactly(NetworkStream s, byte[] buf, int off, int count, CancellationToken ct)
        {
            int read = 0;
            while (read < count)
            {
                ct.ThrowIfCancellationRequested();
                int n = s.Read(buf, off + read, count - read);
                if (n <= 0) return false; // remote closed
                read += n;
            }
            return true;
        }

        public static string TypeOf(string json)
        {
            // cheap probe without a full parse pass on the hot path
            int i = json.IndexOf("\"t\":\"", StringComparison.Ordinal);
            if (i < 0) return null;
            int start = i + 5;
            int end = json.IndexOf('"', start);
            return end > start ? json.Substring(start, end - start) : null;
        }
    }

    /// <summary>One accepted TCP connection; owns its reader thread via RunInBackground.</summary>
    public class WireConnection
    {
        public readonly TcpClient Client;
        public string Label = "unknown";
        public DateTime ConnectedUtc = DateTime.UtcNow;
        private NetworkStream _stream;

        public WireConnection(TcpClient client)
        {
            Client = client;
            try { _stream = client.GetStream(); } catch { _stream = null; }
        }

        public bool Alive => Client?.Connected == true && _stream != null;

        public bool Send(string json)
        {
            if (!Alive) return false;
            try
            {
                byte[] frame = WireCodec.Encode(json);
                _stream.Write(frame, 0, frame.Length);
                _stream.Flush();
                return true;
            }
            catch { return false; }
        }

        public void Close()
        {
            try { _stream?.Close(); } catch { }
            try { Client?.Close(); } catch { }
        }
    }
}
