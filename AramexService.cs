using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Web.Script.Serialization;

namespace BeboClothes
{
    public class AramexDispatchResult
    {
        public bool Success { get; set; }
        public string Mode { get; set; } // "live" or "sandbox"
        public string TrackingNumber { get; set; }
        public string Message { get; set; }
    }

    public class AramexTrackingEvent
    {
        public string Date { get; set; }
        public string Location { get; set; }
        public string Status { get; set; }
    }

    public static class AramexService
    {
        private static readonly HttpClient _http = new HttpClient();

        static AramexService()
        {
            _http.Timeout = TimeSpan.FromSeconds(20);
        }

        public static AramexDispatchResult CreateShipment(Order order, AramexConfig cfg)
        {
            if (cfg != null && cfg.LiveMode && !string.IsNullOrEmpty(cfg.UserName) && !string.IsNullOrEmpty(cfg.AccountNumber))
            {
                return CallLiveAramexCreateShipment(order, cfg);
            }

            // Sandbox / Local Simulation mode (no external API keys required)
            string suffix = Security.GenerateRandomToken(4).ToUpperInvariant();
            string trk = "ARX-EG-" + DateTime.UtcNow.ToString("yyMMdd") + "-" + suffix;
            return new AramexDispatchResult
            {
                Success = true,
                Mode = "sandbox",
                TrackingNumber = trk,
                Message = "تم إنشاء بوليصة شحن أرامكس (وضع التجربة المحلي) بنجاح. يمكنك تفعيل الربط الفعلي من إعدادات أرامكس عند إضافة بيانات حسابك التجاري."
            };
        }

        private static AramexDispatchResult CallLiveAramexCreateShipment(Order order, AramexConfig cfg)
        {
            try
            {
                int totalPieces = 0;
                if (order.Items != null)
                {
                    for (int i = 0; i < order.Items.Count; i++)
                    {
                        totalPieces += order.Items[i].Quantity;
                    }
                }
                if (totalPieces <= 0) totalPieces = 1;

                double codAmount = (order.PaymentMethod == "cod") ? order.Total : 0;

                Dictionary<string, object> clientInfo = new Dictionary<string, object>();
                clientInfo["UserName"] = cfg.UserName;
                clientInfo["Password"] = cfg.Password;
                clientInfo["Version"] = "v1.0";
                clientInfo["AccountNumber"] = cfg.AccountNumber;
                clientInfo["AccountPin"] = cfg.AccountPin;
                clientInfo["AccountEntity"] = string.IsNullOrEmpty(cfg.AccountEntity) ? "CAI" : cfg.AccountEntity;
                clientInfo["AccountCountryCode"] = string.IsNullOrEmpty(cfg.AccountCountryCode) ? "EG" : cfg.AccountCountryCode;

                Dictionary<string, object> shipperAddress = new Dictionary<string, object>();
                shipperAddress["Line1"] = string.IsNullOrEmpty(cfg.OriginAddress) ? "Cairo, Egypt" : cfg.OriginAddress;
                shipperAddress["City"] = string.IsNullOrEmpty(cfg.OriginCity) ? "Cairo" : cfg.OriginCity;
                shipperAddress["CountryCode"] = string.IsNullOrEmpty(cfg.AccountCountryCode) ? "EG" : cfg.AccountCountryCode;

                Dictionary<string, object> shipperContact = new Dictionary<string, object>();
                shipperContact["PersonName"] = "Bebo Clothes";
                shipperContact["CompanyName"] = "Bebo Clothes";
                shipperContact["PhoneNumber1"] = string.IsNullOrEmpty(cfg.OriginPhone) ? "01000000000" : cfg.OriginPhone;

                Dictionary<string, object> shipper = new Dictionary<string, object>();
                shipper["AccountNumber"] = cfg.AccountNumber;
                shipper["PartyAddress"] = shipperAddress;
                shipper["Contact"] = shipperContact;

                Dictionary<string, object> consigneeAddress = new Dictionary<string, object>();
                consigneeAddress["Line1"] = order.Address ?? "";
                consigneeAddress["City"] = string.IsNullOrEmpty(order.City) ? order.Governorate : order.City;
                consigneeAddress["CountryCode"] = "EG";

                Dictionary<string, object> consigneeContact = new Dictionary<string, object>();
                consigneeContact["PersonName"] = order.CustomerName ?? "";
                consigneeContact["PhoneNumber1"] = order.Phone ?? "";

                Dictionary<string, object> consignee = new Dictionary<string, object>();
                consignee["PartyAddress"] = consigneeAddress;
                consignee["Contact"] = consigneeContact;

                Dictionary<string, object> weight = new Dictionary<string, object>();
                weight["Unit"] = "KG";
                weight["Value"] = Math.Max(0.5, totalPieces * 0.45);

                Dictionary<string, object> codVal = new Dictionary<string, object>();
                codVal["CurrencyCode"] = "EGP";
                codVal["Value"] = codAmount;

                Dictionary<string, object> details = new Dictionary<string, object>();
                details["ActualWeight"] = weight;
                details["NumberOfPieces"] = totalPieces;
                details["ProductGroup"] = "DOM";
                details["ProductType"] = "ONP";
                details["PaymentType"] = "P";
                details["DescriptionOfGoods"] = "Ready-made clothing order " + order.OrderCode;
                if (codAmount > 0)
                {
                    details["Services"] = "CODS";
                    details["CashOnDeliveryAmount"] = codVal;
                }

                Dictionary<string, object> shipment = new Dictionary<string, object>();
                shipment["Reference1"] = order.OrderCode;
                shipment["Shipper"] = shipper;
                shipment["Consignee"] = consignee;
                shipment["ShippingDateTime"] = "/Date(" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString() + ")/";
                shipment["Details"] = details;

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["ClientInfo"] = clientInfo;
                payload["Shipments"] = new object[] { shipment };

                JavaScriptSerializer ser = StoreDb.CreateSerializer();
                string jsonBody = ser.Serialize(payload);
                StringContent content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                HttpResponseMessage resp = _http.PostAsync("https://ws.aramex.net/ShippingAPI.V2/Shipping/Service_1_0.svc/json/CreateShipments", content).Result;
                string respBody = resp.Content.ReadAsStringAsync().Result;

                Dictionary<string, object> parsed = ser.Deserialize<Dictionary<string, object>>(respBody);
                bool hasErrors = parsed != null && parsed.ContainsKey("HasErrors") && Convert.ToBoolean(parsed["HasErrors"]);
                if (!resp.IsSuccessStatusCode || hasErrors)
                {
                    return new AramexDispatchResult
                    {
                        Success = false,
                        Mode = "live",
                        TrackingNumber = "",
                        Message = "تعذر إنشاء الشحنة عبر أرامكس: تأكد من صحة بيانات حساب أرامكس أو الاتصال بالإنترنت."
                    };
                }

                string awb = "";
                if (parsed != null && parsed.ContainsKey("Shipments"))
                {
                    IList ships = parsed["Shipments"] as IList;
                    if (ships != null && ships.Count > 0)
                    {
                        Dictionary<string, object> first = ships[0] as Dictionary<string, object>;
                        if (first != null && first.ContainsKey("ID") && first["ID"] != null)
                        {
                            awb = first["ID"].ToString();
                        }
                    }
                }

                if (string.IsNullOrEmpty(awb))
                {
                    awb = "ARX-LIVE-" + order.OrderCode;
                }

                return new AramexDispatchResult
                {
                    Success = true,
                    Mode = "live",
                    TrackingNumber = awb,
                    Message = "تم تسجيل الشحنة بنجاح في نظام أرامكس الرسمي."
                };
            }
            catch (Exception ex)
            {
                return new AramexDispatchResult
                {
                    Success = false,
                    Mode = "live",
                    TrackingNumber = "",
                    Message = "خطأ أثناء الاتصال بخادم أرامكس: " + ex.Message
                };
            }
        }

        public static List<AramexTrackingEvent> GetTrackingTimeline(Order order)
        {
            List<AramexTrackingEvent> events = new List<AramexTrackingEvent>();
            events.Add(new AramexTrackingEvent
            {
                Date = order.CreatedAt,
                Location = "متجر بيبو كلوزيس",
                Status = "تم استلام الطلب وتسجيله (" + order.OrderCode + ")"
            });

            if (order.OrderStatus == "confirmed" || order.OrderStatus == "shipped" || order.OrderStatus == "in_transit" || order.OrderStatus == "delivered")
            {
                events.Add(new AramexTrackingEvent
                {
                    Date = order.UpdatedAt,
                    Location = "مخزن بيبو كلوزيس - تجهيز الطلب",
                    Status = "تم تأكيد الطلب وتجهيز القطع للتغليف"
                });
            }

            if (order.OrderStatus == "shipped" || order.OrderStatus == "in_transit" || order.OrderStatus == "delivered")
            {
                events.Add(new AramexTrackingEvent
                {
                    Date = order.UpdatedAt,
                    Location = "فرع أرامكس الرئيسي - القاهرة",
                    Status = "تم تسليم الشحنة لشركة أرامكس (رقم التتبع: " + (string.IsNullOrEmpty(order.TrackingNumber) ? "قيد الإصدار" : order.TrackingNumber) + ")"
                });
            }

            if (order.OrderStatus == "in_transit" || order.OrderStatus == "delivered")
            {
                events.Add(new AramexTrackingEvent
                {
                    Date = order.UpdatedAt,
                    Location = "مركز توزيع " + order.Governorate,
                    Status = "الشحنة في الطريق مع مندوب أرامكس للتسليم"
                });
            }

            if (order.OrderStatus == "delivered")
            {
                events.Add(new AramexTrackingEvent
                {
                    Date = order.UpdatedAt,
                    Location = order.Governorate + " - " + order.City,
                    Status = "تم تسليم الشحنة للعميل بنجاح"
                });
            }

            if (order.OrderStatus == "cancelled")
            {
                events.Add(new AramexTrackingEvent
                {
                    Date = order.UpdatedAt,
                    Location = "متجر بيبو كلوزيس",
                    Status = "تم إلغاء الطلب"
                });
            }

            return events;
        }
    }
}
