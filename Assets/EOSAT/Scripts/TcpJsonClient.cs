using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Eosat
{
    /// <summary>
    /// Background TCP client that splits the incoming stream into complete JSON objects
    /// (works whether or not the sender puts newlines between messages) and auto-reconnects.
    /// Objects must sit on one line (NDJSON, as the client's smo-vr/1 simulator sends); a newline
    /// inside an unfinished object marks it as truncated.
    /// </summary>
    public class TcpJsonClient : ITelemetryClient
    {
        readonly string host;
        readonly int port;
        readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();
        Thread thread;
        volatile bool running;
        volatile bool connected;
        TcpClient client;

        public bool Connected => connected;
        public string LastError { get; private set; }

        public TcpJsonClient(string host, int port) { this.host = host; this.port = port; }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "EOSAT telemetry" };
            thread.Start();
        }

        public string Label => $"TCP: {host}:{port}";

        public void Stop()
        {
            running = false;
            connected = false;
            try { client?.Close(); } catch { }   // unblocks the reader; the background thread then exits
            thread = null;
            while (messages.TryDequeue(out _)) { }
        }

        public void Disconnect() => Stop();

        public bool TryDequeue(out string json) => messages.TryDequeue(out json);

        readonly object writeLock = new object();
        volatile NetworkStream stream;

        /// <summary>Writes one JSON object + "\n" (status heartbeat, channel-3 requests). False (never throws) if not connected or the write fails.</summary>
        public bool Send(string json)
        {
            var s = stream;
            if (!connected || s == null || string.IsNullOrEmpty(json)) return false;
            var bytes = Encoding.UTF8.GetBytes(json.TrimEnd('\n') + "\n");
            lock (writeLock)
            {
                try { s.Write(bytes, 0, bytes.Length); return true; }
                catch (Exception e) { LastError = "send failed: " + e.Message.Replace("\0", "").Trim(); return false; }
            }
        }

        void Loop()
        {
            while (running)
            {
                try
                {
                    using (client = new TcpClient())
                    {
                        client.NoDelay = true;
                        var ar = client.BeginConnect(host, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(2000)) throw new IOException($"no server on {host}:{port}");
                        client.EndConnect(ar);
                        var ns = client.GetStream();
                        ns.WriteTimeout = 1000;            // a stalled server never blocks the main thread for long
                        stream = ns;
                        connected = true;
                        LastError = null;
                        using (var reader = new StreamReader(ns, Encoding.UTF8))
                            ReadObjects(reader);
                    }
                }
                catch (Exception e) { LastError = e.Message.Replace("\0", "").Trim(); }
                connected = false;
                stream = null;
                if (running) Thread.Sleep(2000);
            }
        }

        void ReadObjects(StreamReader reader)
        {
            var sb = new StringBuilder();
            int depth = 0;
            bool inString = false, escape = false;
            int c;
            while (running && (c = reader.Read()) != -1)
            {
                char ch = (char)c;
                if (ch == '\n' && depth > 0)
                {
                    // smo-vr/1 is newline-delimited: a line that ends before its '}' is a truncated message.
                    // Hand it on so the parser rejects it (counted as bad), then start fresh on the next line.
                    messages.Enqueue(sb.ToString());
                    sb.Clear(); depth = 0; inString = false; escape = false;
                    continue;
                }
                if (depth == 0 && ch != '{') continue; // skip whitespace/newlines between objects
                sb.Append(ch);
                if (inString)
                {
                    if (escape) escape = false;
                    else if (ch == '\\') escape = true;
                    else if (ch == '"') inString = false;
                    continue;
                }
                if (ch == '"') inString = true;
                else if (ch == '{') depth++;
                else if (ch == '}' && --depth == 0)
                {
                    messages.Enqueue(sb.ToString());
                    sb.Clear();
                }
                if (sb.Length > 65536) { sb.Clear(); depth = 0; inString = false; escape = false; } // runaway garbage guard
            }
        }
    }
}
