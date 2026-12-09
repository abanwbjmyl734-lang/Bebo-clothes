using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BeboClothes
{
    public static class ApiHandlers
    {
        public static void HandleApi(AppRequest req, AppResponse res, string uploadsDir)
        {
            string path = req.Path;
            string method = req.Method;
            string ip = req.RemoteIp ?? "127.0.0.1";

            try
            {
                if (path == "/api/health" && method == "GET")
                {
                    WriteJson(res, 200, new Dictionary<string, object> { { "ok", true }, { "store", "Bebo Clothes" } });
                    return;
                }

                if (path == "/api/store" && method == "GET")
                {
                    HandleGetStore(res);
                    return;
                }

                if (path == "/api/upload/receipt" && method == "POST")
                {
                    if (!Security.CheckPublicRateLimit(ip, 10))
                    {
                        WriteError(res, 429, "تم تجاوز الحد المسموح من المحاولات. يرجى الانتظار دقيقة.");
                        return;
                    }
                    HandleImageUpload(req, res, uploadsDir, "rcpt_", ip, "RECEIPT_UPLOADED");
                    return;
                }

                if (path == "/api/orders" && method == "POST")
                {
                    if (!Security.CheckPublicRateLimit(ip, 10))
                    {
                        WriteError(res, 429, "تم إرسال طلبات كثيرة. يرجى الانتظار قليلاً.");
                        return;
                    }
                    HandleCreateOrder(req, res, ip);
                    return;
                }

                if (path == "/api/orders/track" && method == "GET")
                {
                    if (!Security.CheckPublicRateLimit(ip, 25))
                    {
                        WriteError(res, 429, "طلبات تتبع كثيرة، حاول بعد دقيقة.");
                        return;
                    }
                    HandleTrackOrder(req, res);
                    return;
                }

                if (path == "/api/auth/login" && method == "POST")
                {
                    HandleLogin(req, res, ip);
                    return;
                }

                if (path == "/api/auth/logout" && method == "POST")
                {
                    HandleLogout(req, res, ip);
                    return;
                }

                if (path == "/api/auth/session" && method == "GET")
                {
                    HandleGetSession(req, res);
                    return;
                }

                if (path.StartsWith("/api/admin/"))
                {
                    res.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
                    SessionEntry session = AuthenticateAdmin(req, res);
                    if (session == null) return;

                    if (path == "/api/admin/overview" && method == "GET")
                    {
                        HandleAdminOverview(res);
                        return;
                    }
                    if (path == "/api/admin/password" && method == "POST")
                    {
                        HandleChangePassword(req, res, session, ip);
                        return;
                    }
                    if (path == "/api/admin/upload" && method == "POST")
                    {
                        HandleImageUpload(req, res, uploadsDir, "mdl_", ip, "MODEL_IMAGE_UPLOADED");
                        return;
                    }
                    if (path == "/api/admin/products" && method == "POST")
                    {
                        HandleCreateProduct(req, res, ip);
                        return;
                    }
                    if (path.StartsWith("/api/admin/products/"))
                    {
                        string rest = path.Substring("/api/admin/products/".Length);
                        if (rest.EndsWith("/price") && method == "PATCH")
                        {
                            string id = rest.Substring(0, rest.Length - "/price".Length);
                            HandleQuickPriceUpdate(req, res, id, ip);
                            return;
                        }
                        if (method == "PUT")
                        {
                            HandleUpdateProduct(req, res, rest, ip);
                            return;
                        }
                        if (method == "DELETE")
                        {
                            HandleDeleteProduct(res, rest, ip);
                            return;
                        }
                    }
                    if (path.StartsWith("/api/admin/orders/"))
                    {
                        string rest = path.Substring("/api/admin/orders/".Length);
                        if (rest.EndsWith("/ship-aramex") && method == "POST")
                        {
                            string code = rest.Substring(0, rest.Length - "/ship-aramex".Length);
                            HandleShipAramex(res, code, ip);
                            return;
                        }
                        if (method == "PATCH")
                        {
                            HandleUpdateOrder(req, res, rest, ip);
                            return;
                        }
                    }
                    if (path == "/api/admin/settings" && method == "PUT")
                    {
                        HandleUpdateSettings(req, res, ip);
                        return;
                    }
                }

                WriteError(res, 404, "المسار غير موجود.");
            }
            catch (Exception ex)
            {
                WriteError(res, 500, "حدث خطأ غير متوقع في الخادم: " + ex.Message);
            }
        }

        private static void HandleGetStore(AppResponse res)
        {
            Dictionary<string, object> payload = StoreDb.Read(delegate(DatabaseRoot db)
            {
                List<Product> activeProducts = new List<Product>();
                for (int i = 0; i < db.Products.Count; i++)
                {
                    if (db.Products[i].Active) activeProducts.Add(db.Products[i]);
                }

                List<WalletAccount> enabledWallets = new List<WalletAccount>();
                for (int i = 0; i < db.Settings.Wallets.Count; i++)
                {
                    if (db.Settings.Wallets[i].Enabled) enabledWallets.Add(db.Settings.Wallets[i]);
                }

                Dictionary<string, object> pubSettings = new Dictionary<string, object>();
                pubSettings["storeName"] = db.Settings.StoreName;
                pubSettings["storeTagline"] = db.Settings.StoreTagline;
                pubSettings["supportPhone"] = db.Settings.SupportPhone;
                pubSettings["supportWhatsapp"] = db.Settings.SupportWhatsapp;
                pubSettings["codEnabled"] = db.Settings.CodEnabled;
                pubSettings["codExtraFee"] = db.Settings.CodExtraFee;
                pubSettings["wallets"] = enabledWallets;
                pubSettings["governorates"] = db.Settings.Governorates;
                pubSettings["aramexEnabled"] = db.Settings.Aramex != null && db.Settings.Aramex.Enabled;

                Dictionary<string, object> result = new Dictionary<string, object>();
                result["settings"] = pubSettings;
                result["products"] = activeProducts;
                return result;
            });

            WriteJson(res, 200, payload);
        }

        private static void HandleImageUpload(AppRequest req, AppResponse res, string uploadsDir, string prefix, string ip, string auditAction)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null || !body.ContainsKey("dataBase64") || body["dataBase64"] == null)
            {
                WriteError(res, 400, "بيانات الصورة مفقودة.");
                return;
            }

            string b64 = body["dataBase64"].ToString();
            int commaIdx = b64.IndexOf(',');
            if (commaIdx >= 0)
            {
                b64 = b64.Substring(commaIdx + 1);
            }
            if (b64.Length > 7 * 1024 * 1024)
            {
                WriteError(res, 400, "حجم الصورة يتجاوز الحد المسموح (5 ميجابايت).");
                return;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(b64);
            }
            catch
            {
                WriteError(res, 400, "ترميز الصورة غير صالح.");
                return;
            }

            string ext;
            string err;
            if (!Security.ValidateAndDetectImage(raw, out ext, out err))
            {
                WriteError(res, 400, err);
                return;
            }

            if (!Directory.Exists(uploadsDir)) Directory.CreateDirectory(uploadsDir);
            string fileName = prefix + Guid.NewGuid().ToString("N") + ext;
            string fullPath = Path.Combine(uploadsDir, fileName);
            File.WriteAllBytes(fullPath, raw);

            StoreDb.AddAudit(auditAction, ip, "تم رفع صورة: " + fileName);

            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "url", "/uploads/" + fileName }
            });
        }

        private static void HandleCreateOrder(AppRequest req, AppResponse res, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null)
            {
                WriteError(res, 400, "بيانات الطلب غير صالحة.");
                return;
            }

            string customerName = Security.CleanText(GetStr(body, "customerName"), 80);
            string phone = Security.CleanText(GetStr(body, "phone"), 25);
            string governorate = Security.CleanText(GetStr(body, "governorate"), 80);
            string city = Security.CleanText(GetStr(body, "city"), 80);
            string address = Security.CleanText(GetStr(body, "address"), 250);
            string notes = Security.CleanText(GetStr(body, "notes"), 250);
            string paymentMethod = Security.CleanText(GetStr(body, "paymentMethod"), 20);
            string walletProvider = Security.CleanText(GetStr(body, "walletProvider"), 80);
            string walletSender = Security.CleanText(GetStr(body, "walletSenderNumber"), 30);
            string walletTxRef = Security.CleanText(GetStr(body, "walletTxRef"), 80);
            string walletReceipt = Security.CleanText(GetStr(body, "walletReceiptUrl"), 150);

            if (customerName.Length < 2) { WriteError(res, 400, "يرجى إدخال الاسم بالكامل."); return; }
            if (!Regex.IsMatch(phone, @"^[0-9+\-\s]{8,18}$")) { WriteError(res, 400, "يرجى إدخال رقم هاتف صحيح."); return; }
            if (string.IsNullOrEmpty(governorate)) { WriteError(res, 400, "يرجى اختيار المحافظة."); return; }
            if (address.Length < 5) { WriteError(res, 400, "يرجى إدخال العنوان بالتفصيل."); return; }
            if (paymentMethod != "wallet" && paymentMethod != "cod") { WriteError(res, 400, "طريقة الدفع غير صالحة."); return; }

            if (!string.IsNullOrEmpty(walletReceipt) && !walletReceipt.StartsWith("/uploads/rcpt_"))
            {
                walletReceipt = "";
            }

            IList rawItems = body.ContainsKey("items") ? body["items"] as IList : null;
            if (rawItems == null || rawItems.Count == 0)
            {
                WriteError(res, 400, "سلة المشتريات فارغة.");
                return;
            }

            string errorMsg = null;
            Order createdOrder = null;
            string estimatedDays = "2 - 4 أيام عمل";

            StoreDb.Write(delegate(DatabaseRoot db)
            {
                GovernorateRate matchedGov = null;
                for (int i = 0; i < db.Settings.Governorates.Count; i++)
                {
                    if (db.Settings.Governorates[i].Name == governorate)
                    {
                        matchedGov = db.Settings.Governorates[i];
                        break;
                    }
                }
                if (matchedGov == null)
                {
                    errorMsg = "المحافظة المختارة غير متوفرة حالياً.";
                    return false;
                }
                estimatedDays = matchedGov.EstimatedDays;

                if (paymentMethod == "cod" && !db.Settings.CodEnabled)
                {
                    errorMsg = "الدفع عند الاستلام غير مفعل حالياً.";
                    return false;
                }

                if (paymentMethod == "wallet")
                {
                    bool validWallet = false;
                    for (int i = 0; i < db.Settings.Wallets.Count; i++)
                    {
                        if (db.Settings.Wallets[i].Enabled && db.Settings.Wallets[i].Provider == walletProvider)
                        {
                            validWallet = true;
                            break;
                        }
                    }
                    if (!validWallet)
                    {
                        errorMsg = "يرجى اختيار محفظة إلكترونية مفعلة.";
                        return false;
                    }
                    if (!Regex.IsMatch(walletSender, @"^[0-9+\-\s]{8,18}$") || walletTxRef.Length < 3)
                    {
                        errorMsg = "يرجى إدخال رقم المحفظة المُحوّل منها ورقم العملية المرجعي للتحويل.";
                        return false;
                    }
                }

                List<OrderItem> verifiedItems = new List<OrderItem>();
                Dictionary<string, int> requestedStockByProduct = new Dictionary<string, int>();
                double subtotal = 0;

                for (int i = 0; i < rawItems.Count; i++)
                {
                    Dictionary<string, object> itemMap = rawItems[i] as Dictionary<string, object>;
                    if (itemMap == null) { errorMsg = "صيغة المنتج غير صالحة."; return false; }

                    string prodId = Security.CleanText(GetStr(itemMap, "productId"), 40);
                    string size = Security.CleanText(GetStr(itemMap, "size"), 20);
                    string color = Security.CleanText(GetStr(itemMap, "color"), 40);
                    int qty = GetInt(itemMap, "quantity", 0);
                    if (qty <= 0 || qty > 50)
                    {
                        errorMsg = "الكمية غير صالحة.";
                        return false;
                    }

                    Product prod = FindProduct(db, prodId);
                    if (prod == null || !prod.Active)
                    {
                        errorMsg = "أحد الموديلات المختارة غير متاح حالياً.";
                        return false;
                    }

                    int alreadyRequested = requestedStockByProduct.ContainsKey(prod.Id) ? requestedStockByProduct[prod.Id] : 0;
                    if (alreadyRequested + qty > prod.Stock)
                    {
                        errorMsg = "الكمية المطلوبة من (" + prod.Name + ") تتجاوز المخزون المتاح (" + prod.Stock + ").";
                        return false;
                    }
                    requestedStockByProduct[prod.Id] = alreadyRequested + qty;

                    double unitPrice = (prod.SalePrice > 0 && prod.SalePrice < prod.Price) ? prod.SalePrice : prod.Price;
                    double lineTotal = Math.Round(unitPrice * qty, 2);
                    subtotal += lineTotal;

                    verifiedItems.Add(new OrderItem
                    {
                        ProductId = prod.Id,
                        ProductName = prod.Name,
                        Size = string.IsNullOrEmpty(size) ? (prod.Sizes.Count > 0 ? prod.Sizes[0] : "Free") : size,
                        Color = string.IsNullOrEmpty(color) ? (prod.Colors.Count > 0 ? prod.Colors[0] : "قياسي") : color,
                        Quantity = qty,
                        UnitPrice = unitPrice,
                        LineTotal = lineTotal
                    });
                }

                foreach (KeyValuePair<string, int> kv in requestedStockByProduct)
                {
                    Product p = FindProduct(db, kv.Key);
                    if (p != null) p.Stock -= kv.Value;
                }

                double shippingFee = matchedGov.ShippingFee + (paymentMethod == "cod" ? db.Settings.CodExtraFee : 0);
                double total = Math.Round(subtotal + shippingFee, 2);
                string orderCode = "BEBO-" + db.NextOrderSeq.ToString();
                db.NextOrderSeq++;

                string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                createdOrder = new Order
                {
                    OrderCode = orderCode,
                    CustomerName = customerName,
                    Phone = phone,
                    Governorate = governorate,
                    City = city,
                    Address = address,
                    Notes = notes,
                    Items = verifiedItems,
                    Subtotal = Math.Round(subtotal, 2),
                    ShippingFee = Math.Round(shippingFee, 2),
                    Total = total,
                    PaymentMethod = paymentMethod,
                    WalletProvider = paymentMethod == "wallet" ? walletProvider : "",
                    WalletSenderNumber = paymentMethod == "wallet" ? walletSender : "",
                    WalletTxRef = paymentMethod == "wallet" ? walletTxRef : "",
                    WalletReceiptUrl = paymentMethod == "wallet" ? walletReceipt : "",
                    PaymentStatus = paymentMethod == "wallet" ? "pending_verification" : "cod_pending",
                    OrderStatus = "new",
                    ShippingCompany = "Aramex",
                    TrackingNumber = "",
                    AramexMode = (db.Settings.Aramex != null && db.Settings.Aramex.LiveMode) ? "live" : "sandbox",
                    CreatedAt = now,
                    UpdatedAt = now
                };

                db.Orders.Insert(0, createdOrder);
                StoreDb.AddAuditLocked(db, "ORDER_CREATED", ip, "طلب جديد " + orderCode + " بقيمة " + total + " ج.م (" + paymentMethod + ")");
                return true;
            });

            if (errorMsg != null)
            {
                WriteError(res, 400, errorMsg);
                return;
            }

            WriteJson(res, 201, new Dictionary<string, object>
            {
                { "orderCode", createdOrder.OrderCode },
                { "subtotal", createdOrder.Subtotal },
                { "shippingFee", createdOrder.ShippingFee },
                { "total", createdOrder.Total },
                { "estimatedDays", estimatedDays },
                { "paymentMethod", createdOrder.PaymentMethod },
                { "paymentStatus", createdOrder.PaymentStatus }
            });
        }

        private static void HandleTrackOrder(AppRequest req, AppResponse res)
        {
            string code = Security.CleanText(req.GetQuery("code"), 30).ToUpperInvariant();
            string phone = Security.CleanText(req.GetQuery("phone"), 25);

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(phone))
            {
                WriteError(res, 400, "يرجى إدخال رقم الطلب ورقم الهاتف للتحقق.");
                return;
            }

            string cleanInputPhone = Regex.Replace(phone, @"[^0-9]", "");
            if (cleanInputPhone.Length < 4)
            {
                WriteError(res, 400, "رقم الهاتف غير صالح.");
                return;
            }

            Order found = StoreDb.Read(delegate(DatabaseRoot db)
            {
                for (int i = 0; i < db.Orders.Count; i++)
                {
                    Order o = db.Orders[i];
                    if (o.OrderCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    {
                        string cleanOrderPhone = Regex.Replace(o.Phone ?? "", @"[^0-9]", "");
                        if (cleanOrderPhone == cleanInputPhone ||
                            (cleanInputPhone.Length >= 4 && cleanOrderPhone.EndsWith(cleanInputPhone)))
                        {
                            return o;
                        }
                    }
                }
                return null;
            });

            if (found == null)
            {
                WriteError(res, 404, "لم يتم العثور على طلب مطابق لرقم الطلب ورقم الهاتف.");
                return;
            }

            List<AramexTrackingEvent> timeline = AramexService.GetTrackingTimeline(found);
            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "orderCode", found.OrderCode },
                { "customerName", found.CustomerName },
                { "governorate", found.Governorate },
                { "city", found.City },
                { "orderStatus", found.OrderStatus },
                { "paymentMethod", found.PaymentMethod },
                { "paymentStatus", found.PaymentStatus },
                { "shippingCompany", found.ShippingCompany },
                { "trackingNumber", found.TrackingNumber },
                { "total", found.Total },
                { "items", found.Items },
                { "timeline", timeline }
            });
        }

        private static void HandleLogin(AppRequest req, AppResponse res, string ip)
        {
            int retrySec;
            if (!Security.CheckLoginRateLimit(ip, out retrySec))
            {
                res.Headers["Retry-After"] = retrySec.ToString();
                WriteError(res, 429, "تم قفل تسجيل الدخول مؤقتاً بسبب محاولات خاطئة متكررة. حاول بعد " + Math.Ceiling(retrySec / 60.0) + " دقيقة.");
                return;
            }

            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null)
            {
                WriteError(res, 400, "بيانات الدخول غير صالحة.");
                return;
            }

            string username = Security.CleanText(GetStr(body, "username"), 50);
            string password = GetStr(body, "password") ?? "";

            bool valid = StoreDb.Read(delegate(DatabaseRoot db)
            {
                if (db.Admin == null) return false;
                if (!Security.FixedTimeEqualsString(username, db.Admin.Username)) return false;
                return Security.VerifyPassword(password, db.Admin.PasswordSalt, db.Admin.PasswordHash);
            });

            if (!valid)
            {
                bool justLocked;
                Security.RecordFailedLogin(ip, out justLocked);
                StoreDb.AddAudit(justLocked ? "LOGIN_LOCKED" : "LOGIN_FAILED", ip, "محاولة دخول فاشلة للمستخدم: " + username);
                WriteError(res, 401, "اسم المستخدم أو كلمة المرور غير صحيحة.");
                return;
            }

            Security.ClearLoginRateLimit(ip);

            string sessionId = Security.GenerateRandomToken(24);
            string csrfToken = Security.GenerateRandomToken(24);
            long exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();

            bool mustChange = false;
            StoreDb.Write(delegate(DatabaseRoot db)
            {
                db.Sessions.Add(new SessionEntry
                {
                    SessionId = sessionId,
                    CsrfToken = csrfToken,
                    Username = username,
                    ExpiresUnix = exp,
                    Ip = ip
                });
                if (db.Sessions.Count > 20)
                {
                    db.Sessions.RemoveRange(0, db.Sessions.Count - 20);
                }
                mustChange = db.Admin.MustChangePassword;
                StoreDb.AddAuditLocked(db, "LOGIN_SUCCESS", ip, "تسجيل دخول ناجح للمالك (" + username + ")");
                return true;
            });

            string signedCookie = Security.SignSessionToken(sessionId, exp);
            SetSessionCookie(res, signedCookie, 12 * 3600);

            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "authenticated", true },
                { "username", username },
                { "mustChangePassword", mustChange },
                { "csrfToken", csrfToken }
            });
        }

        private static void HandleLogout(AppRequest req, AppResponse res, string ip)
        {
            string cookieVal = req.GetCookie("bebo_session");
            string sessionId;
            long exp;
            if (Security.VerifySignedSessionToken(cookieVal, out sessionId, out exp))
            {
                StoreDb.Write(delegate(DatabaseRoot db)
                {
                    db.Sessions.RemoveAll(delegate(SessionEntry s) { return s.SessionId == sessionId; });
                    StoreDb.AddAuditLocked(db, "LOGOUT", ip, "تم تسجيل الخروج من لوحة التحكم.");
                    return true;
                });
            }
            SetSessionCookie(res, "", -3600);
            WriteJson(res, 200, new Dictionary<string, object> { { "ok", true } });
        }

        private static void HandleGetSession(AppRequest req, AppResponse res)
        {
            res.Headers["Cache-Control"] = "no-store";
            SessionEntry session = FindActiveSession(req);
            if (session == null)
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "authenticated", false } });
                return;
            }
            bool mustChange = StoreDb.Read(delegate(DatabaseRoot db) { return db.Admin.MustChangePassword; });
            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "authenticated", true },
                { "username", session.Username },
                { "mustChangePassword", mustChange },
                { "csrfToken", session.CsrfToken }
            });
        }

        private static SessionEntry FindActiveSession(AppRequest req)
        {
            string cookieVal = req.GetCookie("bebo_session");
            string sessionId;
            long exp;
            if (!Security.VerifySignedSessionToken(cookieVal, out sessionId, out exp))
                return null;

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return StoreDb.Read(delegate(DatabaseRoot db)
            {
                for (int i = 0; i < db.Sessions.Count; i++)
                {
                    SessionEntry s = db.Sessions[i];
                    if (s.SessionId == sessionId && s.ExpiresUnix >= now)
                    {
                        return s;
                    }
                }
                return null;
            });
        }

        private static SessionEntry AuthenticateAdmin(AppRequest req, AppResponse res)
        {
            SessionEntry session = FindActiveSession(req);
            if (session == null)
            {
                WriteError(res, 401, "انتهت الجلسة أو غير مصرح بالدخول. يرجى تسجيل الدخول.");
                return null;
            }

            string method = req.Method;
            if (method == "POST" || method == "PUT" || method == "PATCH" || method == "DELETE")
            {
                string csrfHeader = req.GetHeader("X-CSRF-Token");
                if (string.IsNullOrEmpty(csrfHeader) || !Security.FixedTimeEqualsString(csrfHeader, session.CsrfToken))
                {
                    WriteError(res, 403, "فشل التحقق الأمني (CSRF Token غير صالح).");
                    return null;
                }
            }

            return session;
        }

        private static void HandleChangePassword(AppRequest req, AppResponse res, SessionEntry session, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "طلب غير صالح."); return; }

            string currentPassword = GetStr(body, "currentPassword") ?? "";
            string newPassword = GetStr(body, "newPassword") ?? "";
            string newUsername = Security.CleanText(GetStr(body, "newUsername"), 40);

            if (newPassword.Length < 8)
            {
                WriteError(res, 400, "كلمة المرور الجديدة يجب أن تكون 8 أحرف على الأقل وتحتوي أرقاماً وحروفاً.");
                return;
            }

            string err = null;
            string newSessionId = Security.GenerateRandomToken(24);
            string newCsrf = Security.GenerateRandomToken(24);
            long exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();

            StoreDb.Write(delegate(DatabaseRoot db)
            {
                if (!Security.VerifyPassword(currentPassword, db.Admin.PasswordSalt, db.Admin.PasswordHash))
                {
                    err = "كلمة المرور الحالية غير صحيحة.";
                    return false;
                }

                string salt;
                string hash = Security.HashPassword(newPassword, out salt);
                db.Admin.PasswordSalt = salt;
                db.Admin.PasswordHash = hash;
                db.Admin.MustChangePassword = false;
                if (!string.IsNullOrEmpty(newUsername) && newUsername.Length >= 3)
                {
                    db.Admin.Username = newUsername;
                }

                db.Sessions.Clear();
                db.Sessions.Add(new SessionEntry
                {
                    SessionId = newSessionId,
                    CsrfToken = newCsrf,
                    Username = db.Admin.Username,
                    ExpiresUnix = exp,
                    Ip = ip
                });

                StoreDb.AddAuditLocked(db, "PASSWORD_CHANGED", ip, "تم تغيير كلمة مرور المالك وتدوير جميع الجلسات.");
                return true;
            });

            if (err != null)
            {
                WriteError(res, 400, err);
                return;
            }

            SetSessionCookie(res, Security.SignSessionToken(newSessionId, exp), 12 * 3600);
            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "ok", true },
                { "csrfToken", newCsrf },
                { "message", "تم تحديث كلمة المرور بنجاح." }
            });
        }

        private static void HandleAdminOverview(AppResponse res)
        {
            Dictionary<string, object> data = StoreDb.Read(delegate(DatabaseRoot db)
            {
                double totalRevenue = 0;
                int pendingWalletCount = 0;
                int newOrdersCount = 0;
                int shippedCount = 0;

                for (int i = 0; i < db.Orders.Count; i++)
                {
                    Order o = db.Orders[i];
                    if (o.OrderStatus != "cancelled") totalRevenue += o.Total;
                    if (o.PaymentStatus == "pending_verification") pendingWalletCount++;
                    if (o.OrderStatus == "new") newOrdersCount++;
                    if (o.OrderStatus == "shipped" || o.OrderStatus == "in_transit" || o.OrderStatus == "delivered") shippedCount++;
                }

                Dictionary<string, object> stats = new Dictionary<string, object>();
                stats["totalProducts"] = db.Products.Count;
                stats["totalOrders"] = db.Orders.Count;
                stats["totalRevenue"] = Math.Round(totalRevenue, 2);
                stats["pendingWalletCount"] = pendingWalletCount;
                stats["newOrdersCount"] = newOrdersCount;
                stats["shippedCount"] = shippedCount;

                Dictionary<string, object> aramexSafe = new Dictionary<string, object>();
                aramexSafe["enabled"] = db.Settings.Aramex.Enabled;
                aramexSafe["liveMode"] = db.Settings.Aramex.LiveMode;
                aramexSafe["userName"] = db.Settings.Aramex.UserName;
                aramexSafe["hasPassword"] = !string.IsNullOrEmpty(db.Settings.Aramex.Password);
                aramexSafe["accountNumber"] = db.Settings.Aramex.AccountNumber;
                aramexSafe["hasPin"] = !string.IsNullOrEmpty(db.Settings.Aramex.AccountPin);
                aramexSafe["accountEntity"] = db.Settings.Aramex.AccountEntity;
                aramexSafe["accountCountryCode"] = db.Settings.Aramex.AccountCountryCode;
                aramexSafe["originCity"] = db.Settings.Aramex.OriginCity;
                aramexSafe["originAddress"] = db.Settings.Aramex.OriginAddress;
                aramexSafe["originPhone"] = db.Settings.Aramex.OriginPhone;

                Dictionary<string, object> settingsSafe = new Dictionary<string, object>();
                settingsSafe["storeName"] = db.Settings.StoreName;
                settingsSafe["storeTagline"] = db.Settings.StoreTagline;
                settingsSafe["supportPhone"] = db.Settings.SupportPhone;
                settingsSafe["supportWhatsapp"] = db.Settings.SupportWhatsapp;
                settingsSafe["codEnabled"] = db.Settings.CodEnabled;
                settingsSafe["codExtraFee"] = db.Settings.CodExtraFee;
                settingsSafe["wallets"] = db.Settings.Wallets;
                settingsSafe["governorates"] = db.Settings.Governorates;
                settingsSafe["aramex"] = aramexSafe;

                Dictionary<string, object> resMap = new Dictionary<string, object>();
                resMap["stats"] = stats;
                resMap["products"] = db.Products;
                resMap["orders"] = db.Orders;
                resMap["settings"] = settingsSafe;
                resMap["auditLogs"] = db.AuditLogs;
                resMap["mustChangePassword"] = db.Admin.MustChangePassword;
                return resMap;
            });

            WriteJson(res, 200, data);
        }

        private static void HandleCreateProduct(AppRequest req, AppResponse res, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "بيانات الموديل غير صالحة."); return; }

            string name = Security.CleanText(GetStr(body, "name"), 120);
            string category = Security.CleanText(GetStr(body, "category"), 50);
            double price = GetDouble(body, "price", -1);
            double salePrice = GetDouble(body, "salePrice", 0);
            string description = Security.CleanText(GetStr(body, "description"), 600);
            int stock = GetInt(body, "stock", 0);
            string imageUrl = Security.CleanText(GetStr(body, "imageUrl"), 200);
            bool featured = GetBool(body, "featured", false);
            bool active = GetBool(body, "active", true);
            List<string> sizes = GetStringList(body, "sizes", new List<string> { "M", "L", "XL" });
            List<string> colors = GetStringList(body, "colors", new List<string> { "أسود" });

            if (name.Length < 2) { WriteError(res, 400, "يرجى إدخال اسم الموديل."); return; }
            if (price <= 0) { WriteError(res, 400, "يرجى إدخال سعر صحيح أكبر من صفر."); return; }
            if (salePrice < 0 || salePrice >= price) salePrice = 0;
            if (stock < 0) stock = 0;
            if (string.IsNullOrEmpty(imageUrl) || (!imageUrl.StartsWith("/uploads/") && !imageUrl.StartsWith("/assets/")))
            {
                imageUrl = "/assets/model-hoodie.svg";
            }

            Product created = StoreDb.Write(delegate(DatabaseRoot db)
            {
                string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                string id = "MDL-" + db.NextProductSeq.ToString();
                db.NextProductSeq++;

                Product p = new Product
                {
                    Id = id,
                    Name = name,
                    Category = string.IsNullOrEmpty(category) ? "كاجوال" : category,
                    Price = Math.Round(price, 2),
                    SalePrice = Math.Round(salePrice, 2),
                    Description = description,
                    Sizes = sizes,
                    Colors = colors,
                    Stock = stock,
                    ImageUrl = imageUrl,
                    Featured = featured,
                    Active = active,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                db.Products.Insert(0, p);
                StoreDb.AddAuditLocked(db, "PRODUCT_CREATED", ip, "إضافة موديل جديد: " + p.Name + " (" + p.Price + " ج.م)");
                return p;
            });

            WriteJson(res, 201, created);
        }

        private static void HandleUpdateProduct(AppRequest req, AppResponse res, string prodId, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "بيانات التحديث غير صالحة."); return; }

            Product updated = StoreDb.Write(delegate(DatabaseRoot db)
            {
                Product p = FindProduct(db, prodId);
                if (p == null) return null;

                string name = Security.CleanText(GetStr(body, "name"), 120);
                if (!string.IsNullOrEmpty(name)) p.Name = name;

                string cat = Security.CleanText(GetStr(body, "category"), 50);
                if (!string.IsNullOrEmpty(cat)) p.Category = cat;

                double price = GetDouble(body, "price", -1);
                if (price > 0) p.Price = Math.Round(price, 2);

                if (body.ContainsKey("salePrice"))
                {
                    double sp = GetDouble(body, "salePrice", 0);
                    p.SalePrice = (sp > 0 && sp < p.Price) ? Math.Round(sp, 2) : 0;
                }

                if (body.ContainsKey("description")) p.Description = Security.CleanText(GetStr(body, "description"), 600);
                if (body.ContainsKey("stock")) p.Stock = Math.Max(0, GetInt(body, "stock", p.Stock));

                if (body.ContainsKey("imageUrl"))
                {
                    string img = Security.CleanText(GetStr(body, "imageUrl"), 200);
                    if (img.StartsWith("/uploads/") || img.StartsWith("/assets/")) p.ImageUrl = img;
                }

                if (body.ContainsKey("sizes")) p.Sizes = GetStringList(body, "sizes", p.Sizes);
                if (body.ContainsKey("colors")) p.Colors = GetStringList(body, "colors", p.Colors);
                if (body.ContainsKey("featured")) p.Featured = GetBool(body, "featured", p.Featured);
                if (body.ContainsKey("active")) p.Active = GetBool(body, "active", p.Active);
                p.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

                StoreDb.AddAuditLocked(db, "PRODUCT_UPDATED", ip, "تحديث الموديل " + p.Id + " (" + p.Name + ") - السعر: " + p.Price);
                return p;
            });

            if (updated == null) { WriteError(res, 404, "الموديل غير موجود."); return; }
            WriteJson(res, 200, updated);
        }

        private static void HandleQuickPriceUpdate(AppRequest req, AppResponse res, string prodId, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "بيانات السعر غير صالحة."); return; }

            double newPrice = GetDouble(body, "price", -1);
            double newSale = GetDouble(body, "salePrice", 0);
            if (newPrice <= 0)
            {
                WriteError(res, 400, "السعر يجب أن يكون أكبر من صفر.");
                return;
            }
            if (newSale < 0 || newSale >= newPrice) newSale = 0;

            Product updated = StoreDb.Write(delegate(DatabaseRoot db)
            {
                Product p = FindProduct(db, prodId);
                if (p == null) return null;

                double oldPrice = p.Price;
                double oldSale = p.SalePrice;
                p.Price = Math.Round(newPrice, 2);
                p.SalePrice = Math.Round(newSale, 2);
                if (body.ContainsKey("stock")) p.Stock = Math.Max(0, GetInt(body, "stock", p.Stock));
                if (body.ContainsKey("active")) p.Active = GetBool(body, "active", p.Active);
                p.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

                StoreDb.AddAuditLocked(db, "PRICE_UPDATED", ip,
                    string.Format("تعديل سعر {0} ({1}): من {2} (خصم {3}) إلى {4} (خصم {5})",
                    p.Id, p.Name, oldPrice, oldSale, p.Price, p.SalePrice));
                return p;
            });

            if (updated == null) { WriteError(res, 404, "الموديل غير موجود."); return; }
            WriteJson(res, 200, updated);
        }

        private static void HandleDeleteProduct(AppResponse res, string prodId, string ip)
        {
            bool deleted = StoreDb.Write(delegate(DatabaseRoot db)
            {
                for (int i = 0; i < db.Products.Count; i++)
                {
                    if (db.Products[i].Id == prodId)
                    {
                        string name = db.Products[i].Name;
                        db.Products.RemoveAt(i);
                        StoreDb.AddAuditLocked(db, "PRODUCT_DELETED", ip, "حذف الموديل: " + prodId + " (" + name + ")");
                        return true;
                    }
                }
                return false;
            });

            if (!deleted) { WriteError(res, 404, "الموديل غير موجود."); return; }
            WriteJson(res, 200, new Dictionary<string, object> { { "ok", true } });
        }

        private static void HandleUpdateOrder(AppRequest req, AppResponse res, string orderCode, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "بيانات غير صالحة."); return; }

            string newOrderStatus = Security.CleanText(GetStr(body, "orderStatus"), 30);
            string newPayStatus = Security.CleanText(GetStr(body, "paymentStatus"), 30);

            Order updated = StoreDb.Write(delegate(DatabaseRoot db)
            {
                Order o = FindOrder(db, orderCode);
                if (o == null) return null;

                string prevStatus = o.OrderStatus;
                if (!string.IsNullOrEmpty(newOrderStatus))
                {
                    if (newOrderStatus == "new" || newOrderStatus == "confirmed" || newOrderStatus == "shipped" ||
                        newOrderStatus == "in_transit" || newOrderStatus == "delivered" || newOrderStatus == "cancelled")
                    {
                        if (prevStatus != "cancelled" && newOrderStatus == "cancelled" && o.Items != null)
                        {
                            for (int i = 0; i < o.Items.Count; i++)
                            {
                                Product p = FindProduct(db, o.Items[i].ProductId);
                                if (p != null) p.Stock += o.Items[i].Quantity;
                            }
                        }
                        o.OrderStatus = newOrderStatus;
                    }
                }

                if (!string.IsNullOrEmpty(newPayStatus))
                {
                    if (newPayStatus == "pending_verification" || newPayStatus == "paid" ||
                        newPayStatus == "cod_pending" || newPayStatus == "rejected")
                    {
                        o.PaymentStatus = newPayStatus;
                    }
                }

                o.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                StoreDb.AddAuditLocked(db, "ORDER_STATUS_UPDATED", ip,
                    string.Format("تحديث الطلب {0}: حالة الطلب={1}، حالة الدفع={2}", o.OrderCode, o.OrderStatus, o.PaymentStatus));
                return o;
            });

            if (updated == null) { WriteError(res, 404, "الطلب غير موجود."); return; }
            WriteJson(res, 200, updated);
        }

        private static void HandleShipAramex(AppResponse res, string orderCode, string ip)
        {
            Order target = null;
            AramexConfig cfg = null;

            StoreDb.Read(delegate(DatabaseRoot db)
            {
                target = FindOrder(db, orderCode);
                cfg = db.Settings.Aramex;
                return true;
            });

            if (target == null) { WriteError(res, 404, "الطلب غير موجود."); return; }
            if (target.OrderStatus == "cancelled") { WriteError(res, 400, "لا يمكن شحن طلب ملغى."); return; }

            AramexDispatchResult dispatch = AramexService.CreateShipment(target, cfg);
            if (!dispatch.Success)
            {
                WriteError(res, 502, dispatch.Message);
                return;
            }

            Order updated = StoreDb.Write(delegate(DatabaseRoot db)
            {
                Order o = FindOrder(db, orderCode);
                if (o == null) return null;
                o.ShippingCompany = "Aramex";
                o.TrackingNumber = dispatch.TrackingNumber;
                o.AramexMode = dispatch.Mode;
                if (o.OrderStatus == "new" || o.OrderStatus == "confirmed")
                {
                    o.OrderStatus = "shipped";
                }
                o.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
                StoreDb.AddAuditLocked(db, "ARAMEX_DISPATCHED", ip,
                    string.Format("إصدار بوليصة أرامكس للطلب {0}: {1} ({2})", o.OrderCode, o.TrackingNumber, o.AramexMode));
                return o;
            });

            WriteJson(res, 200, new Dictionary<string, object>
            {
                { "order", updated },
                { "message", dispatch.Message }
            });
        }

        private static void HandleUpdateSettings(AppRequest req, AppResponse res, string ip)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body == null) { WriteError(res, 400, "بيانات الإعدادات غير صالحة."); return; }

            StoreDb.Write(delegate(DatabaseRoot db)
            {
                if (body.ContainsKey("storeName"))
                {
                    string sn = Security.CleanText(GetStr(body, "storeName"), 80);
                    if (!string.IsNullOrEmpty(sn)) db.Settings.StoreName = sn;
                }
                if (body.ContainsKey("storeTagline")) db.Settings.StoreTagline = Security.CleanText(GetStr(body, "storeTagline"), 180);
                if (body.ContainsKey("supportPhone")) db.Settings.SupportPhone = Security.CleanText(GetStr(body, "supportPhone"), 25);
                if (body.ContainsKey("supportWhatsapp")) db.Settings.SupportWhatsapp = Security.CleanText(GetStr(body, "supportWhatsapp"), 25);
                if (body.ContainsKey("codEnabled")) db.Settings.CodEnabled = GetBool(body, "codEnabled", db.Settings.CodEnabled);
                if (body.ContainsKey("codExtraFee")) db.Settings.CodExtraFee = Math.Max(0, GetDouble(body, "codExtraFee", db.Settings.CodExtraFee));

                if (body.ContainsKey("wallets"))
                {
                    IList rawWallets = body["wallets"] as IList;
                    if (rawWallets != null)
                    {
                        List<WalletAccount> newWallets = new List<WalletAccount>();
                        for (int i = 0; i < rawWallets.Count; i++)
                        {
                            Dictionary<string, object> w = rawWallets[i] as Dictionary<string, object>;
                            if (w == null) continue;
                            string provider = Security.CleanText(GetStr(w, "provider"), 80);
                            if (string.IsNullOrEmpty(provider)) continue;
                            newWallets.Add(new WalletAccount
                            {
                                Id = string.IsNullOrEmpty(GetStr(w, "id")) ? ("w-" + (i + 1)) : Security.CleanText(GetStr(w, "id"), 20),
                                Provider = provider,
                                Number = Security.CleanText(GetStr(w, "number"), 40),
                                HolderName = Security.CleanText(GetStr(w, "holderName"), 80),
                                Enabled = GetBool(w, "enabled", true),
                                Instructions = Security.CleanText(GetStr(w, "instructions"), 240)
                            });
                        }
                        if (newWallets.Count > 0) db.Settings.Wallets = newWallets;
                    }
                }

                if (body.ContainsKey("governorates"))
                {
                    IList rawGovs = body["governorates"] as IList;
                    if (rawGovs != null)
                    {
                        List<GovernorateRate> newGovs = new List<GovernorateRate>();
                        for (int i = 0; i < rawGovs.Count; i++)
                        {
                            Dictionary<string, object> g = rawGovs[i] as Dictionary<string, object>;
                            if (g == null) continue;
                            string name = Security.CleanText(GetStr(g, "name"), 80);
                            if (string.IsNullOrEmpty(name)) continue;
                            newGovs.Add(new GovernorateRate
                            {
                                Name = name,
                                ShippingFee = Math.Max(0, GetDouble(g, "shippingFee", 60)),
                                EstimatedDays = Security.CleanText(GetStr(g, "estimatedDays"), 40)
                            });
                        }
                        if (newGovs.Count > 0) db.Settings.Governorates = newGovs;
                    }
                }

                if (body.ContainsKey("aramex"))
                {
                    Dictionary<string, object> a = body["aramex"] as Dictionary<string, object>;
                    if (a != null)
                    {
                        db.Settings.Aramex.Enabled = GetBool(a, "enabled", db.Settings.Aramex.Enabled);
                        db.Settings.Aramex.LiveMode = GetBool(a, "liveMode", db.Settings.Aramex.LiveMode);
                        if (a.ContainsKey("userName")) db.Settings.Aramex.UserName = Security.CleanText(GetStr(a, "userName"), 100);
                        if (a.ContainsKey("password"))
                        {
                            string pw = GetStr(a, "password");
                            if (!string.IsNullOrEmpty(pw)) db.Settings.Aramex.Password = pw;
                        }
                        if (a.ContainsKey("accountNumber")) db.Settings.Aramex.AccountNumber = Security.CleanText(GetStr(a, "accountNumber"), 60);
                        if (a.ContainsKey("accountPin"))
                        {
                            string pin = GetStr(a, "accountPin");
                            if (!string.IsNullOrEmpty(pin)) db.Settings.Aramex.AccountPin = pin;
                        }
                        if (a.ContainsKey("accountEntity")) db.Settings.Aramex.AccountEntity = Security.CleanText(GetStr(a, "accountEntity"), 10);
                        if (a.ContainsKey("accountCountryCode")) db.Settings.Aramex.AccountCountryCode = Security.CleanText(GetStr(a, "accountCountryCode"), 10);
                        if (a.ContainsKey("originCity")) db.Settings.Aramex.OriginCity = Security.CleanText(GetStr(a, "originCity"), 60);
                        if (a.ContainsKey("originAddress")) db.Settings.Aramex.OriginAddress = Security.CleanText(GetStr(a, "originAddress"), 160);
                        if (a.ContainsKey("originPhone")) db.Settings.Aramex.OriginPhone = Security.CleanText(GetStr(a, "originPhone"), 25);
                    }
                }

                StoreDb.AddAuditLocked(db, "SETTINGS_UPDATED", ip, "تم تحديث إعدادات المحفظة والشحن وأرامكس.");
                return true;
            });

            WriteJson(res, 200, new Dictionary<string, object> { { "ok", true }, { "message", "تم حفظ الإعدادات بنجاح." } });
        }

        private static Product FindProduct(DatabaseRoot db, string id)
        {
            for (int i = 0; i < db.Products.Count; i++)
            {
                if (db.Products[i].Id == id) return db.Products[i];
            }
            return null;
        }

        private static Order FindOrder(DatabaseRoot db, string code)
        {
            for (int i = 0; i < db.Orders.Count; i++)
            {
                if (db.Orders[i].OrderCode.Equals(code, StringComparison.OrdinalIgnoreCase)) return db.Orders[i];
            }
            return null;
        }

        private static Dictionary<string, object> ReadJsonBody(AppRequest req)
        {
            string raw = req.BodyText;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            JavaScriptSerializer ser = StoreDb.CreateSerializer();
            return ser.Deserialize<Dictionary<string, object>>(raw);
        }

        private static string GetStr(Dictionary<string, object> map, string key)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return "";
            return val.ToString();
        }

        private static double GetDouble(Dictionary<string, object> map, string key, double fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            double d;
            if (double.TryParse(val.ToString(), out d)) return d;
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> map, string key, int fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            int n;
            if (int.TryParse(val.ToString(), out n)) return n;
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> map, string key, bool fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            bool b;
            if (bool.TryParse(val.ToString(), out b)) return b;
            return fallback;
        }

        private static List<string> GetStringList(Dictionary<string, object> map, string key, List<string> fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            IList arr = val as IList;
            if (arr == null) return fallback;
            List<string> list = new List<string>();
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] == null) continue;
                string s = Security.CleanText(arr[i].ToString(), 40);
                if (!string.IsNullOrEmpty(s)) list.Add(s);
            }
            return list.Count > 0 ? list : fallback;
        }

        private static void SetSessionCookie(AppResponse res, string value, int maxAgeSec)
        {
            string header = string.Format("bebo_session={0}; Path=/; HttpOnly; SameSite=Strict; Max-Age={1}", value, maxAgeSec);
            res.SetCookies.Add(header);
        }

        public static void WriteJson(AppResponse res, int statusCode, object payload)
        {
            res.StatusCode = statusCode;
            res.ContentType = "application/json; charset=utf-8";
            JavaScriptSerializer ser = StoreDb.CreateSerializer();
            string json = ser.Serialize(payload);
            res.BodyBytes = Encoding.UTF8.GetBytes(json);
        }

        public static void WriteError(AppResponse res, int statusCode, string message)
        {
            WriteJson(res, statusCode, new Dictionary<string, object>
            {
                { "error", message }
            });
        }
    }
}
