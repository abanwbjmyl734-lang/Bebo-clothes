using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BeboClothes
{
    public class Product
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public double Price { get; set; }
        public double SalePrice { get; set; }
        public string Description { get; set; }
        public List<string> Sizes { get; set; }
        public List<string> Colors { get; set; }
        public int Stock { get; set; }
        public string ImageUrl { get; set; }
        public bool Featured { get; set; }
        public bool Active { get; set; }
        public string CreatedAt { get; set; }
        public string UpdatedAt { get; set; }
    }

    public class OrderItem
    {
        public string ProductId { get; set; }
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Color { get; set; }
        public int Quantity { get; set; }
        public double UnitPrice { get; set; }
        public double LineTotal { get; set; }
    }

    public class Order
    {
        public string OrderCode { get; set; }
        public string CustomerName { get; set; }
        public string Phone { get; set; }
        public string Governorate { get; set; }
        public string City { get; set; }
        public string Address { get; set; }
        public string Notes { get; set; }
        public List<OrderItem> Items { get; set; }
        public double Subtotal { get; set; }
        public double ShippingFee { get; set; }
        public double Total { get; set; }
        public string PaymentMethod { get; set; } // "wallet" | "cod"
        public string WalletProvider { get; set; }
        public string WalletSenderNumber { get; set; }
        public string WalletTxRef { get; set; }
        public string WalletReceiptUrl { get; set; }
        public string PaymentStatus { get; set; } // "pending_verification" | "paid" | "cod_pending" | "rejected"
        public string OrderStatus { get; set; }   // "new" | "confirmed" | "shipped" | "in_transit" | "delivered" | "cancelled"
        public string ShippingCompany { get; set; }
        public string TrackingNumber { get; set; }
        public string AramexMode { get; set; }
        public string CreatedAt { get; set; }
        public string UpdatedAt { get; set; }
    }

    public class WalletAccount
    {
        public string Id { get; set; }
        public string Provider { get; set; }
        public string Number { get; set; }
        public string HolderName { get; set; }
        public bool Enabled { get; set; }
        public string Instructions { get; set; }
    }

    public class GovernorateRate
    {
        public string Name { get; set; }
        public double ShippingFee { get; set; }
        public string EstimatedDays { get; set; }
    }

    public class AramexConfig
    {
        public bool Enabled { get; set; }
        public bool LiveMode { get; set; }
        public string UserName { get; set; }
        public string Password { get; set; }
        public string AccountNumber { get; set; }
        public string AccountPin { get; set; }
        public string AccountEntity { get; set; }
        public string AccountCountryCode { get; set; }
        public string OriginCity { get; set; }
        public string OriginAddress { get; set; }
        public string OriginPhone { get; set; }
    }

    public class StoreSettings
    {
        public string StoreName { get; set; }
        public string StoreTagline { get; set; }
        public string SupportPhone { get; set; }
        public string SupportWhatsapp { get; set; }
        public bool CodEnabled { get; set; }
        public double CodExtraFee { get; set; }
        public List<WalletAccount> Wallets { get; set; }
        public List<GovernorateRate> Governorates { get; set; }
        public AramexConfig Aramex { get; set; }
    }

    public class AdminCredentials
    {
        public string Username { get; set; }
        public string PasswordHash { get; set; }
        public string PasswordSalt { get; set; }
        public bool MustChangePassword { get; set; }
    }

    public class AuditEntry
    {
        public string Timestamp { get; set; }
        public string Action { get; set; }
        public string Ip { get; set; }
        public string Details { get; set; }
    }

    public class SessionEntry
    {
        public string SessionId { get; set; }
        public string CsrfToken { get; set; }
        public string Username { get; set; }
        public long ExpiresUnix { get; set; }
        public string Ip { get; set; }
    }

    public class DatabaseRoot
    {
        public int NextOrderSeq { get; set; }
        public int NextProductSeq { get; set; }
        public AdminCredentials Admin { get; set; }
        public StoreSettings Settings { get; set; }
        public List<Product> Products { get; set; }
        public List<Order> Orders { get; set; }
        public List<AuditEntry> AuditLogs { get; set; }
        public List<SessionEntry> Sessions { get; set; }
    }

    public static class StoreDb
    {
        private static readonly object _dbLock = new object();
        private static string _dbPath;
        private static DatabaseRoot _db;

        public static void Init(string dbPath)
        {
            _dbPath = dbPath;
            string dir = Path.GetDirectoryName(dbPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            lock (_dbLock)
            {
                if (File.Exists(_dbPath))
                {
                    string json = File.ReadAllText(_dbPath, Encoding.UTF8);
                    JavaScriptSerializer ser = CreateSerializer();
                    _db = ser.Deserialize<DatabaseRoot>(json);
                    if (_db == null) _db = CreateSeedDatabase();
                    EnsureCollections(_db);
                    PruneExpiredSessionsLocked();
                }
                else
                {
                    _db = CreateSeedDatabase();
                    SaveLocked();
                }
            }
        }

        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 32 * 1024 * 1024;
            return ser;
        }

        public static T Read<T>(Func<DatabaseRoot, T> reader)
        {
            lock (_dbLock)
            {
                return reader(_db);
            }
        }

        public static T Write<T>(Func<DatabaseRoot, T> mutator)
        {
            lock (_dbLock)
            {
                T result = mutator(_db);
                SaveLocked();
                return result;
            }
        }

        public static void AddAudit(string action, string ip, string details)
        {
            lock (_dbLock)
            {
                AddAuditLocked(_db, action, ip, details);
                SaveLocked();
            }
        }

        public static void AddAuditLocked(DatabaseRoot db, string action, string ip, string details)
        {
            if (db.AuditLogs == null) db.AuditLogs = new List<AuditEntry>();
            db.AuditLogs.Insert(0, new AuditEntry
            {
                Timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Action = action,
                Ip = ip ?? "unknown",
                Details = details ?? ""
            });
            if (db.AuditLogs.Count > 500)
            {
                db.AuditLogs.RemoveRange(500, db.AuditLogs.Count - 500);
            }
        }

        private static void PruneExpiredSessionsLocked()
        {
            if (_db.Sessions == null)
            {
                _db.Sessions = new List<SessionEntry>();
                return;
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _db.Sessions.RemoveAll(delegate(SessionEntry s) { return s.ExpiresUnix < now; });
        }

        private static void EnsureCollections(DatabaseRoot db)
        {
            if (db.Products == null) db.Products = new List<Product>();
            if (db.Orders == null) db.Orders = new List<Order>();
            if (db.AuditLogs == null) db.AuditLogs = new List<AuditEntry>();
            if (db.Sessions == null) db.Sessions = new List<SessionEntry>();
            if (db.Settings == null) db.Settings = CreateDefaultSettings();
            if (db.Settings.Wallets == null) db.Settings.Wallets = new List<WalletAccount>();
            if (db.Settings.Governorates == null) db.Settings.Governorates = new List<GovernorateRate>();
            if (db.Settings.Aramex == null) db.Settings.Aramex = CreateDefaultAramex();
            if (db.Admin == null)
            {
                string salt;
                string hash = Security.HashPassword("Bebo@2026!Admin", out salt);
                db.Admin = new AdminCredentials
                {
                    Username = "admin",
                    PasswordHash = hash,
                    PasswordSalt = salt,
                    MustChangePassword = true
                };
            }
        }

        private static void SaveLocked()
        {
            JavaScriptSerializer ser = CreateSerializer();
            string json = ser.Serialize(_db);
            string tmp = _dbPath + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            if (File.Exists(_dbPath))
            {
                File.Replace(tmp, _dbPath, null);
            }
            else
            {
                File.Move(tmp, _dbPath);
            }
        }

        private static AramexConfig CreateDefaultAramex()
        {
            return new AramexConfig
            {
                Enabled = true,
                LiveMode = false,
                UserName = "",
                Password = "",
                AccountNumber = "",
                AccountPin = "",
                AccountEntity = "CAI",
                AccountCountryCode = "EG",
                OriginCity = "Cairo",
                OriginAddress = "القاهرة - مصر",
                OriginPhone = "01000000000"
            };
        }

        private static StoreSettings CreateDefaultSettings()
        {
            List<WalletAccount> wallets = new List<WalletAccount>();
            wallets.Add(new WalletAccount
            {
                Id = "w-vf",
                Provider = "فودافون كاش (Vodafone Cash)",
                Number = "01000000000",
                HolderName = "بيبو كلوزيس",
                Enabled = true,
                Instructions = "حوّل إجمالي الطلب على رقم فودافون كاش ثم أدخل رقم محفظتك ورقم العملية المرجعي."
            });
            wallets.Add(new WalletAccount
            {
                Id = "w-ec",
                Provider = "اتصالات كاش (Etisalat Cash)",
                Number = "01100000000",
                HolderName = "بيبو كلوزيس",
                Enabled = true,
                Instructions = "حوّل المبلغ على رقم اتصالات كاش وأرفق رقم العملية."
            });
            wallets.Add(new WalletAccount
            {
                Id = "w-oc",
                Provider = "أورنج كاش (Orange Cash)",
                Number = "01200000000",
                HolderName = "بيبو كلوزيس",
                Enabled = false,
                Instructions = "حوّل المبلغ على رقم أورنج كاش وأدخل رقم التحويل."
            });

            List<GovernorateRate> govs = new List<GovernorateRate>();
            govs.Add(new GovernorateRate { Name = "القاهرة", ShippingFee = 55, EstimatedDays = "1 - 2 يوم عمل" });
            govs.Add(new GovernorateRate { Name = "الجيزة", ShippingFee = 55, EstimatedDays = "1 - 2 يوم عمل" });
            govs.Add(new GovernorateRate { Name = "الإسكندرية", ShippingFee = 70, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "القليوبية", ShippingFee = 65, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "الشرقية", ShippingFee = 75, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "الدقهلية", ShippingFee = 75, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "الغربية", ShippingFee = 75, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "المنوفية", ShippingFee = 75, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "البحيرة", ShippingFee = 80, EstimatedDays = "2 - 4 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "السويس / الإسماعيلية / بورسعيد", ShippingFee = 80, EstimatedDays = "2 - 3 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "الفيوم / بني سويف", ShippingFee = 85, EstimatedDays = "3 - 4 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "المنيا / أسيوط / سوهاج", ShippingFee = 95, EstimatedDays = "3 - 5 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "قنا / الأقصر / أسوان", ShippingFee = 105, EstimatedDays = "4 - 5 أيام عمل" });
            govs.Add(new GovernorateRate { Name = "البحر الأحمر / مطروح / سيناء", ShippingFee = 120, EstimatedDays = "4 - 6 أيام عمل" });

            return new StoreSettings
            {
                StoreName = "بيبو كلوزيس",
                StoreTagline = "أحلى موديلات اللبس الجاهز بأحسن سعر",
                SupportPhone = "01000000000",
                SupportWhatsapp = "201000000000",
                CodEnabled = true,
                CodExtraFee = 15,
                Wallets = wallets,
                Governorates = govs,
                Aramex = CreateDefaultAramex()
            };
        }

        private static DatabaseRoot CreateSeedDatabase()
        {
            string salt;
            string hash = Security.HashPassword("Bebo@2026!Admin", out salt);
            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

            List<Product> products = new List<Product>();
            products.Add(new Product
            {
                Id = "MDL-101",
                Name = "هودي أوفر سايز قطن ميلتون ثقيل",
                Category = "رجالي",
                Price = 850,
                SalePrice = 699,
                Description = "هودي شتوي قطن صافي 100% مبطن ميلتون ناعم جداً، قصة أوفر سايز عصرية وثابتة اللون بعد الغسيل.",
                Sizes = new List<string> { "M", "L", "XL", "XXL" },
                Colors = new List<string> { "أسود", "رمادي فاتح", "بيج" },
                Stock = 28,
                ImageUrl = "/assets/model-hoodie.svg",
                Featured = true,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            products.Add(new Product
            {
                Id = "MDL-102",
                Name = "جاكيت جينز كلاسيك مبطن شيربا",
                Category = "رجالي",
                Price = 1450,
                SalePrice = 1190,
                Description = "جاكيت دينم ثقيل ببطانة شيربا دافئة، مناسب للخروجات اليومية والشتاء البارد.",
                Sizes = new List<string> { "M", "L", "XL" },
                Colors = new List<string> { "أزرق غامق", "أسود فحمي" },
                Stock = 15,
                ImageUrl = "/assets/model-jacket.svg",
                Featured = true,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            products.Add(new Product
            {
                Id = "MDL-103",
                Name = "كوت صوف طويل برباط خصر أنيق",
                Category = "حريمي",
                Price = 1850,
                SalePrice = 1550,
                Description = "معطف حريمي راقٍ من الصوف الناعم ببطانة ستان كاملة وقصة تبرز الأناقة في المناسبات والعمل.",
                Sizes = new List<string> { "S", "M", "L", "XL" },
                Colors = new List<string> { "جملي", "أسود", "أوف وايت" },
                Stock = 19,
                ImageUrl = "/assets/model-coat.svg",
                Featured = true,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            products.Add(new Product
            {
                Id = "MDL-104",
                Name = "طقم تريكو ناعم قطعتين (بلوفر + بنطلون)",
                Category = "حريمي",
                Price = 1200,
                SalePrice = 0,
                Description = "طقم مريح وأنيق من خيوط التريكو التركي الفاخر، لا يوبر ومناسب للاستقبال والخروجات الهادئة.",
                Sizes = new List<string> { "S", "M", "L", "XL" },
                Colors = new List<string> { "موكا", "زيتوني", "كشمير" },
                Stock = 22,
                ImageUrl = "/assets/model-knit.svg",
                Featured = false,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            products.Add(new Product
            {
                Id = "MDL-105",
                Name = "قميص أوكسفورد سليم فيت قطن مصري",
                Category = "كاجوال",
                Price = 650,
                SalePrice = 540,
                Description = "قميص كاجوال وفورمال بخامة قطن مصري فاخر سهل الكي مع تطريز شعار بيبو الدقيق.",
                Sizes = new List<string> { "M", "L", "XL", "XXL" },
                Colors = new List<string> { "أبيض", "سماوي", "كحلي" },
                Stock = 35,
                ImageUrl = "/assets/model-shirt.svg",
                Featured = true,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });
            products.Add(new Product
            {
                Id = "MDL-106",
                Name = "ترينج أطفال قطن مطبوع رياضي",
                Category = "أطفال",
                Price = 580,
                SalePrice = 490,
                Description = "طقم أطفال عملي ومريح جداً للعب والحركة من القطن الطبيعي الآمن على البشرة.",
                Sizes = new List<string> { "4Y", "6Y", "8Y", "10Y", "12Y" },
                Colors = new List<string> { "كحلي × أصفر", "أحمر × أسود" },
                Stock = 30,
                ImageUrl = "/assets/model-kids.svg",
                Featured = false,
                Active = true,
                CreatedAt = now,
                UpdatedAt = now
            });

            DatabaseRoot root = new DatabaseRoot
            {
                NextOrderSeq = 1001,
                NextProductSeq = 107,
                Admin = new AdminCredentials
                {
                    Username = "admin",
                    PasswordHash = hash,
                    PasswordSalt = salt,
                    MustChangePassword = true
                },
                Settings = CreateDefaultSettings(),
                Products = products,
                Orders = new List<Order>(),
                AuditLogs = new List<AuditEntry>(),
                Sessions = new List<SessionEntry>()
            };

            AddAuditLocked(root, "SYSTEM_INIT", "127.0.0.1", "تم تهيئة قاعدة بيانات متجر بيبو كلوزيس بأمان.");
            return root;
        }
    }
}
