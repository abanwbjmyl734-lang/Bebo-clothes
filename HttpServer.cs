using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace BeboClothes
{
    public class AppRequest
    {
        public string Method { get; set; }
        public string RawUrl { get; set; }
        public string Path { get; set; }
        public Dictionary<string, string> Query { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public Dictionary<string, string> Cookies { get; set; }
        public byte[] BodyBytes { get; set; }
        public string RemoteIp { get; set; }

        public string GetHeader(string name)
        {
            string val;
            if (Headers != null && Headers.TryGetValue(name, out val)) return val;
            return null;
        }

        public string GetQuery(string name)
        {
            string val;
            if (Query != null && Query.TryGetValue(name, out val)) return val;
            return null;
        }

        public string GetCookie(string name)
        {
            string val;
            if (Cookies != null && Cookies.TryGetValue(name, out val)) return val;
            return null;
        }

        public string BodyText
        {
            get
            {
                if (BodyBytes == null || BodyBytes.Length == 0) return "";
                return Encoding.UTF8.GetString(BodyBytes);
            }
        }
    }

    public class AppResponse
    {
        public int StatusCode { get; set; }
        public string ContentType { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public List<string> SetCookies { get; set; }
        public byte[] BodyBytes { get; set; }

        public AppResponse()
        {
            StatusCode = 200;
            ContentType = "text/plain; charset=utf-8";
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            SetCookies = new List<string>();
            BodyBytes = new byte[0];
        }
    }

    public static class MiniHttpServer
    {
        public static void Run(int port, Action<AppRequest, AppResponse> handler)
        {
            TcpListener v4 = new TcpListener(IPAddress.Loopback, port);
            v4.Start();

            try
            {
                if (Socket.OSSupportsIPv6)
                {
                    TcpListener v6 = new TcpListener(IPAddress.IPv6Loopback, port);
                    v6.Start();
                    Thread v6Thread = new Thread(delegate()
                    {
                        AcceptLoop(v6, handler);
                    });
                    v6Thread.IsBackground = true;
                    v6Thread.Start();
                }
            }
            catch
            {
            }

            AcceptLoop(v4, handler);
        }

        private static void AcceptLoop(TcpListener listener, Action<AppRequest, AppResponse> handler)
        {
            while (true)
            {
                TcpClient client = listener.AcceptTcpClient();
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    HandleClient((TcpClient)state, handler);
                }, client);
            }
        }

        private static void HandleClient(TcpClient client, Action<AppRequest, AppResponse> handler)
        {
            try
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 15000;
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    AppRequest req = ReadRequest(stream, client);
                    if (req == null) return;

                    AppResponse res = new AppResponse();
                    handler(req, res);
                    WriteResponse(stream, res);
                }
            }
            catch
            {
            }
        }

        private static AppRequest ReadRequest(NetworkStream stream, TcpClient client)
        {
            byte[] buffer = new byte[8192];
            MemoryStream ms = new MemoryStream();
            int headerEnd = -1;

            while (ms.Length < 65536)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                ms.Write(buffer, 0, read);
                byte[] cur = ms.ToArray();
                headerEnd = FindHeaderEnd(cur);
                if (headerEnd >= 0) break;
            }

            if (headerEnd < 0) return null;

            byte[] initialBytes = ms.ToArray();
            string headerText = Encoding.ASCII.GetString(initialBytes, 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2) return null;

            string method = reqLine[0].Trim().ToUpperInvariant();
            string rawUrl = reqLine[1].Trim();

            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    string k = lines[i].Substring(0, colon).Trim();
                    string v = lines[i].Substring(colon + 1).Trim();
                    headers[k] = v;
                }
            }

            int contentLength = 0;
            string clStr;
            if (headers.TryGetValue("Content-Length", out clStr))
            {
                int.TryParse(clStr, out contentLength);
            }
            if (contentLength < 0 || contentLength > 10 * 1024 * 1024)
            {
                return null;
            }

            int bodyStart = headerEnd + 4;
            int alreadyRead = initialBytes.Length - bodyStart;
            byte[] bodyBytes = new byte[contentLength];
            if (contentLength > 0)
            {
                int copyLen = Math.Min(alreadyRead, contentLength);
                if (copyLen > 0)
                {
                    Buffer.BlockCopy(initialBytes, bodyStart, bodyBytes, 0, copyLen);
                }
                int offset = copyLen;
                while (offset < contentLength)
                {
                    int read = stream.Read(bodyBytes, offset, contentLength - offset);
                    if (read <= 0) break;
                    offset += read;
                }
            }

            string path = rawUrl;
            string queryStr = "";
            int qIdx = rawUrl.IndexOf('?');
            if (qIdx >= 0)
            {
                path = rawUrl.Substring(0, qIdx);
                queryStr = rawUrl.Substring(qIdx + 1);
            }
            path = Uri.UnescapeDataString(path);

            Dictionary<string, string> query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(queryStr))
            {
                string[] pairs = queryStr.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    if (string.IsNullOrEmpty(pairs[i])) continue;
                    int eq = pairs[i].IndexOf('=');
                    if (eq >= 0)
                    {
                        string qk = Uri.UnescapeDataString(pairs[i].Substring(0, eq).Replace('+', ' '));
                        string qv = Uri.UnescapeDataString(pairs[i].Substring(eq + 1).Replace('+', ' '));
                        query[qk] = qv;
                    }
                    else
                    {
                        query[Uri.UnescapeDataString(pairs[i])] = "";
                    }
                }
            }

            Dictionary<string, string> cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string cookieHeader;
            if (headers.TryGetValue("Cookie", out cookieHeader) && !string.IsNullOrEmpty(cookieHeader))
            {
                string[] cparts = cookieHeader.Split(';');
                for (int i = 0; i < cparts.Length; i++)
                {
                    string part = cparts[i].Trim();
                    int eq = part.IndexOf('=');
                    if (eq > 0)
                    {
                        cookies[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
                    }
                }
            }

            string remoteIp = "127.0.0.1";
            IPEndPoint ep = client.Client.RemoteEndPoint as IPEndPoint;
            if (ep != null && ep.Address != null)
            {
                remoteIp = ep.Address.ToString();
            }

            return new AppRequest
            {
                Method = method,
                RawUrl = rawUrl,
                Path = path,
                Query = query,
                Headers = headers,
                Cookies = cookies,
                BodyBytes = bodyBytes,
                RemoteIp = remoteIp
            };
        }

        private static int FindHeaderEnd(byte[] buf)
        {
            for (int i = 0; i <= buf.Length - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                    return i;
            }
            return -1;
        }

        private static void WriteResponse(NetworkStream stream, AppResponse res)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(res.StatusCode).Append(' ').Append(GetReason(res.StatusCode)).Append("\r\n");
            sb.Append("Content-Type: ").Append(res.ContentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(res.BodyBytes != null ? res.BodyBytes.Length : 0).Append("\r\n");
            sb.Append("Connection: close\r\n");

            foreach (KeyValuePair<string, string> kv in res.Headers)
            {
                sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            }
            for (int i = 0; i < res.SetCookies.Count; i++)
            {
                sb.Append("Set-Cookie: ").Append(res.SetCookies[i]).Append("\r\n");
            }
            sb.Append("\r\n");

            byte[] hdr = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(hdr, 0, hdr.Length);
            if (res.BodyBytes != null && res.BodyBytes.Length > 0)
            {
                stream.Write(res.BodyBytes, 0, res.BodyBytes.Length);
            }
            stream.Flush();
        }

        private static string GetReason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 201: return "Created";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 429: return "Too Many Requests";
                case 502: return "Bad Gateway";
                default: return "Internal Server Error";
            }
        }
    }
}
