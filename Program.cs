using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BeboClothes
{
    public class Program
    {
        private static string _baseDir;
        private static string _publicDir;
        private static string _uploadsDir;
        private static readonly Dictionary<string, string> _mimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=utf-8" },
            { ".css", "text/css; charset=utf-8" },
            { ".js", "application/javascript; charset=utf-8" },
            { ".json", "application/json; charset=utf-8" },
            { ".svg", "image/svg+xml" },
            { ".png", "image/png" },
            { ".jpg", "image/jpeg" },
            { ".jpeg", "image/jpeg" },
            { ".webp", "image/webp" },
            { ".gif", "image/gif" },
            { ".ico", "image/x-icon" }
        };

        public static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!Directory.Exists(Path.Combine(_baseDir, "public")))
            {
                string cwd = Directory.GetCurrentDirectory();
                if (Directory.Exists(Path.Combine(cwd, "public")))
                {
                    _baseDir = cwd;
                }
            }

            _publicDir = Path.GetFullPath(Path.Combine(_baseDir, "public"));
            string dataDir = Path.GetFullPath(Path.Combine(_baseDir, "data"));
            _uploadsDir = Path.GetFullPath(Path.Combine(dataDir, "uploads"));
            if (!Directory.Exists(_uploadsDir)) Directory.CreateDirectory(_uploadsDir);

            Security.InitSecret(Path.Combine(dataDir, "secret.key"));
            StoreDb.Init(Path.Combine(dataDir, "db.json"));

            int port = 3000;
            string envPort = Environment.GetEnvironmentVariable("PORT");
            if (!string.IsNullOrEmpty(envPort))
            {
                int p;
                if (int.TryParse(envPort, out p) && p > 0 && p < 65536) port = p;
            }
            if (args != null && args.Length > 0)
            {
                int p;
                if (int.TryParse(args[0], out p) && p > 0 && p < 65536) port = p;
            }

            Console.WriteLine("================================================");
            Console.WriteLine("  Bebo Clothes Store Server (بيبو كلوزيس)");
            Console.WriteLine("  Storefront : http://127.0.0.1:" + port + "/");
            Console.WriteLine("  Admin Panel: http://127.0.0.1:" + port + "/admin");
            Console.WriteLine("================================================");

            MiniHttpServer.Run(port, ProcessRequest);
        }

        private static void ProcessRequest(AppRequest req, AppResponse res)
        {
            try
            {
                ApplySecurityHeaders(res);
                string path = req.Path;

                if (path.StartsWith("/api/"))
                {
                    ApiHandlers.HandleApi(req, res, _uploadsDir);
                    return;
                }

                if (path.StartsWith("/uploads/"))
                {
                    string rel = path.Substring("/uploads/".Length);
                    ServeSafeFile(res, _uploadsDir, rel, true);
                    return;
                }

                string target = path;
                if (target == "/" || target == "") target = "/index.html";
                else if (target == "/admin" || target == "/admin/") target = "/admin.html";

                string cleanRel = target.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                ServeSafeFile(res, _publicDir, cleanRel, false);
            }
            catch (Exception ex)
            {
                ApiHandlers.WriteError(res, 500, "خطأ داخلي: " + ex.Message);
            }
        }

        private static void ApplySecurityHeaders(AppResponse res)
        {
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["X-Frame-Options"] = "DENY";
            res.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            res.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            res.Headers["Content-Security-Policy"] =
                "default-src 'self'; " +
                "img-src 'self' data: blob:; " +
                "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
                "font-src 'self' https://fonts.gstatic.com; " +
                "script-src 'self'; " +
                "connect-src 'self'; " +
                "frame-ancestors 'none'; " +
                "base-uri 'self'; " +
                "form-action 'self'";
        }

        private static void ServeSafeFile(AppResponse res, string rootDir, string relPath, bool isUpload)
        {
            if (string.IsNullOrEmpty(relPath) || relPath.IndexOf('\0') >= 0 || relPath.Contains(".."))
            {
                res.StatusCode = 403;
                res.BodyBytes = Encoding.UTF8.GetBytes("403 Forbidden");
                return;
            }

            string fullRoot = Path.GetFullPath(rootDir);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString()))
                fullRoot += Path.DirectorySeparatorChar;

            string candidate = Path.GetFullPath(Path.Combine(fullRoot, relPath));
            if (!candidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                res.StatusCode = 404;
                res.BodyBytes = Encoding.UTF8.GetBytes("404 Not Found");
                return;
            }

            string ext = Path.GetExtension(candidate);
            string mime;
            if (!_mimeTypes.TryGetValue(ext, out mime))
            {
                mime = "application/octet-stream";
            }
            if (isUpload && ext.Equals(".svg", StringComparison.OrdinalIgnoreCase))
            {
                res.StatusCode = 403;
                res.BodyBytes = Encoding.UTF8.GetBytes("403 Forbidden");
                return;
            }

            res.StatusCode = 200;
            res.ContentType = mime;
            res.BodyBytes = File.ReadAllBytes(candidate);
        }
    }
}
