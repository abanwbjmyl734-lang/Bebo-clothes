using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace BeboClothes
{
    public static class Security
    {
        private static byte[] _hmacSecret;
        private static readonly object _rateLock = new object();
        private static readonly Dictionary<string, RateLimitState> _loginAttempts = new Dictionary<string, RateLimitState>();
        private static readonly Dictionary<string, RateLimitState> _publicApiAttempts = new Dictionary<string, RateLimitState>();

        public class RateLimitState
        {
            public int Count;
            public DateTime WindowStart;
            public DateTime LockedUntil;
        }

        public static void InitSecret(string secretFilePath)
        {
            if (File.Exists(secretFilePath))
            {
                string b64 = File.ReadAllText(secretFilePath, Encoding.UTF8).Trim();
                byte[] loaded = Convert.FromBase64String(b64);
                if (loaded.Length >= 32)
                {
                    _hmacSecret = loaded;
                    return;
                }
            }

            byte[] secret = new byte[64];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(secret);
            }
            string dir = Path.GetDirectoryName(secretFilePath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(secretFilePath, Convert.ToBase64String(secret), Encoding.UTF8);
            _hmacSecret = secret;
        }

        public static string GenerateRandomToken(int byteLength)
        {
            byte[] buf = new byte[byteLength];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            return ToHex(buf);
        }

        public static string HashPassword(string password, out string saltBase64)
        {
            byte[] salt = new byte[32];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(salt);
            }
            saltBase64 = Convert.ToBase64String(salt);

            using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password, salt, 120000, HashAlgorithmName.SHA256))
            {
                byte[] hash = pbkdf2.GetBytes(32);
                return Convert.ToBase64String(hash);
            }
        }

        public static bool VerifyPassword(string password, string saltBase64, string expectedHashBase64)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(expectedHashBase64))
                return false;

            try
            {
                byte[] salt = Convert.FromBase64String(saltBase64);
                byte[] expected = Convert.FromBase64String(expectedHashBase64);
                using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password, salt, 120000, HashAlgorithmName.SHA256))
                {
                    byte[] actual = pbkdf2.GetBytes(expected.Length);
                    return FixedTimeEquals(actual, expected);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= (a[i] ^ b[i]);
            }
            return diff == 0;
        }

        public static bool FixedTimeEqualsString(string a, string b)
        {
            if (a == null || b == null) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a);
            byte[] bb = Encoding.UTF8.GetBytes(b);
            return FixedTimeEquals(ba, bb);
        }

        public static string SignSessionToken(string sessionId, long expiresUnix)
        {
            string payload = sessionId + "." + expiresUnix.ToString();
            string sig = ComputeHmac(payload);
            return payload + "." + sig;
        }

        public static bool VerifySignedSessionToken(string token, out string sessionId, out long expiresUnix)
        {
            sessionId = null;
            expiresUnix = 0;
            if (string.IsNullOrEmpty(token)) return false;

            string[] parts = token.Split('.');
            if (parts.Length != 3) return false;

            long exp;
            if (!long.TryParse(parts[1], out exp)) return false;

            string payload = parts[0] + "." + parts[1];
            string expectedSig = ComputeHmac(payload);
            if (!FixedTimeEqualsString(parts[2], expectedSig)) return false;

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (exp < now) return false;

            sessionId = parts[0];
            expiresUnix = exp;
            return true;
        }

        private static string ComputeHmac(string data)
        {
            using (HMACSHA256 hmac = new HMACSHA256(_hmacSecret))
            {
                byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
                return ToHex(hash);
            }
        }

        private static string ToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2"));
            }
            return sb.ToString();
        }

        public static bool CheckLoginRateLimit(string ip, out int retryAfterSeconds)
        {
            retryAfterSeconds = 0;
            lock (_rateLock)
            {
                DateTime now = DateTime.UtcNow;
                RateLimitState st;
                if (!_loginAttempts.TryGetValue(ip, out st))
                {
                    return true;
                }
                if (st.LockedUntil > now)
                {
                    retryAfterSeconds = (int)Math.Ceiling((st.LockedUntil - now).TotalSeconds);
                    return false;
                }
                if ((now - st.WindowStart).TotalMinutes >= 10)
                {
                    _loginAttempts.Remove(ip);
                }
                return true;
            }
        }

        public static void RecordFailedLogin(string ip, out bool justLocked)
        {
            justLocked = false;
            lock (_rateLock)
            {
                DateTime now = DateTime.UtcNow;
                RateLimitState st;
                if (!_loginAttempts.TryGetValue(ip, out st) || (now - st.WindowStart).TotalMinutes >= 10)
                {
                    st = new RateLimitState { Count = 0, WindowStart = now, LockedUntil = DateTime.MinValue };
                    _loginAttempts[ip] = st;
                }
                st.Count++;
                if (st.Count >= 5)
                {
                    st.LockedUntil = now.AddMinutes(15);
                    justLocked = true;
                }
            }
        }

        public static void ClearLoginRateLimit(string ip)
        {
            lock (_rateLock)
            {
                _loginAttempts.Remove(ip);
            }
        }

        public static bool CheckPublicRateLimit(string ip, int maxPerMinute)
        {
            lock (_rateLock)
            {
                DateTime now = DateTime.UtcNow;
                RateLimitState st;
                if (!_publicApiAttempts.TryGetValue(ip, out st) || (now - st.WindowStart).TotalMinutes >= 1)
                {
                    _publicApiAttempts[ip] = new RateLimitState { Count = 1, WindowStart = now };
                    return true;
                }
                st.Count++;
                return st.Count <= maxPerMinute;
            }
        }

        public static bool ValidateAndDetectImage(byte[] bytes, out string extension, out string error)
        {
            extension = null;
            error = null;
            if (bytes == null || bytes.Length < 12)
            {
                error = "الملف فارغ أو تالف.";
                return false;
            }
            if (bytes.Length > 5 * 1024 * 1024)
            {
                error = "حجم الصورة يتجاوز الحد الأقصى (5 ميجابايت).";
                return false;
            }

            // Magic-byte verification (only PNG, JPEG, GIF, WEBP allowed; SVG/HTML/JS blocked)
            bool isJpg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            bool isGif = bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38;
            bool isWebp = bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                          bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50;

            if (isJpg) extension = ".jpg";
            else if (isPng) extension = ".png";
            else if (isGif) extension = ".gif";
            else if (isWebp) extension = ".webp";
            else
            {
                error = "صيغة الملف غير مدعومة. يُسمح فقط بصور JPG أو PNG أو WebP أو GIF.";
                return false;
            }

            // For JPG/PNG/GIF, verify actual image decoding via System.Drawing
            if (!isWebp)
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(bytes))
                    using (Image img = Image.FromStream(ms, true, true))
                    {
                        if (img.Width <= 0 || img.Height <= 0 || img.Width > 8000 || img.Height > 8000)
                        {
                            error = "أبعاد الصورة غير صالحة.";
                            return false;
                        }
                    }
                }
                catch
                {
                    error = "الملف ليس صورة صالحة.";
                    return false;
                }
            }

            return true;
        }

        public static string CleanText(string input, int maxLength)
        {
            if (string.IsNullOrEmpty(input)) return "";
            string trimmed = input.Trim();
            StringBuilder sb = new StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == '\0') continue;
                if (char.IsControl(c) && c != '\n' && c != '\r' && c != '\t') continue;
                sb.Append(c);
                if (sb.Length >= maxLength) break;
            }
            return sb.ToString();
        }
    }
}
