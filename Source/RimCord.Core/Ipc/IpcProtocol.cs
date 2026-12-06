using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RimCord.Core.Ipc
{
    public enum IpcOpcode { Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4 }

    public static class IpcFraming
    {
        public const int HeaderSize = 8;
        public const int MaxPayloadBytes = 64 * 1024;

        public static byte[] Encode(IpcOpcode opcode, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json ?? "{}");
            if (payload.Length > MaxPayloadBytes) throw new InvalidDataException("IPC payload too large.");
            var frame = new byte[HeaderSize + payload.Length];
            WriteInt32(frame, 0, (int)opcode);
            WriteInt32(frame, 4, payload.Length);
            Buffer.BlockCopy(payload, 0, frame, HeaderSize, payload.Length);
            return frame;
        }

        /// <summary>Writes the whole frame in one call so header and body never interleave.</summary>
        public static void Write(Stream stream, IpcOpcode opcode, string json)
        {
            byte[] frame = Encode(opcode, json);
            stream.Write(frame, 0, frame.Length);
            stream.Flush();
        }

        public static bool TryRead(Stream stream, out IpcOpcode opcode, out string json)
        {
            opcode = IpcOpcode.Close;
            json = null;
            var header = new byte[HeaderSize];
            int got = ReadExact(stream, header, HeaderSize);
            if (got == 0) return false;
            if (got < HeaderSize) throw new EndOfStreamException("Truncated IPC header.");
            int op = ReadInt32(header, 0);
            int length = ReadInt32(header, 4);
            if (op < 0 || op > 4) throw new InvalidDataException("Unknown IPC opcode " + op);
            if (length < 0 || length > MaxPayloadBytes) throw new InvalidDataException("IPC frame length out of range: " + length);
            var body = new byte[length];
            if (length > 0 && ReadExact(stream, body, length) < length) throw new EndOfStreamException("Truncated IPC payload.");
            opcode = (IpcOpcode)op;
            json = Encoding.UTF8.GetString(body);
            return true;
        }

        public static int ReadExact(Stream stream, byte[] buffer, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static void WriteInt32(byte[] b, int o, int v)
        {
            b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24);
        }

        private static int ReadInt32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }

    public sealed class IpcResponse
    {
        public string Cmd;
        public string Evt;
        public string Nonce;
        public string ErrorMessage;
        public bool IsReady => Cmd == "DISPATCH" && Evt == "READY";
        public bool IsError => Evt == "ERROR";
    }

    public static class IpcPayloads
    {
        public static string Handshake(string clientId)
            => new JsonWriter().BeginObject().Prop("v", 1).Prop("client_id", clientId).EndObject().ToString();

        public static string SetActivity(int pid, PresenceSnapshot snapshot, string nonce)
        {
            var w = new JsonWriter().BeginObject().Prop("cmd", "SET_ACTIVITY");
            w.Name("args").BeginObject().Prop("pid", pid).Name("activity");
            if (snapshot == null) w.Null(); else snapshot.WriteActivity(w);
            w.EndObject();
            w.Prop("nonce", nonce).EndObject();
            return w.ToString();
        }

        public static IpcResponse Parse(string json)
        {
            if (!JsonReader.TryParse(json, out object parsed) || !(parsed is IDictionary<string, object> o)) return null;
            var r = new IpcResponse
            {
                Cmd = JsonObj.Str(o, "cmd"),
                Evt = JsonObj.Str(o, "evt"),
                Nonce = JsonObj.Str(o, "nonce"),
            };
            if (r.IsError) r.ErrorMessage = JsonObj.Str(JsonObj.Obj(o, "data"), "message") ?? "Unknown error";
            return r;
        }
    }

    public static class IpcEndpoints
    {
        public const int MaxIndex = 10;

        public static IEnumerable<string> WindowsPipeNames()
        {
            for (int i = 0; i < MaxIndex; i++) yield return "discord-ipc-" + i;
        }

        /// <summary>
        /// Unix socket candidates: Discord uses $XDG_RUNTIME_DIR (Linux) or $TMPDIR (macOS). Flatpak and Snap
        /// builds place the socket in sandbox subdirectories. Shared /tmp is only used when no per-user
        /// directory is set.
        /// </summary>
        public static List<string> UnixSocketPaths(Func<string, string> getEnv)
        {
            var roots = new List<string>();
            foreach (var name in new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" })
            {
                string v = getEnv(name);
                if (!string.IsNullOrEmpty(v) && !roots.Contains(v.TrimEnd('/'))) roots.Add(v.TrimEnd('/'));
            }
            if (roots.Count == 0) roots.Add("/tmp");

            var subdirs = new[] { "", "app/com.discordapp.Discord/", "app/com.discordapp.DiscordCanary/", "snap.discord/", "snap.discord-canary/", ".flatpak/com.discordapp.Discord/xdg-run/" };
            var paths = new List<string>();
            foreach (var root in roots)
                foreach (var sub in subdirs)
                    for (int i = 0; i < MaxIndex; i++)
                        paths.Add(root + "/" + sub + "discord-ipc-" + i);
            return paths;
        }
    }
}
