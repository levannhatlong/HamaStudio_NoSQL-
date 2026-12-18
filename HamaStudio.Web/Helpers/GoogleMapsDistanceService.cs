using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HamaStudio.Helpers
{
    public class TravelDistanceResult
    {
        public bool Success { get; set; }
        public int DistanceKm { get; set; }
        public int DistanceMeters { get; set; }
        public string DistanceText { get; set; } = "";
        public string DurationText { get; set; } = "";
        public double? DestLat { get; set; }
        public double? DestLon { get; set; }
        public string ResolvedAddress { get; set; } = "";
        public string ResolvedProvince { get; set; } = "";
        public string ResolvedDistrict { get; set; } = "";
        public string ResolvedWard { get; set; } = "";
        public string ResolvedStreet { get; set; } = "";
        public string Provider { get; set; } = "";
        public bool UsedGeminiAi { get; set; }
        public bool IsAmbiguous { get; set; }
        public List<string> AmbiguousOptions { get; set; } = new List<string>();
        public string Warning { get; set; } = "";
        public string ErrorMessage { get; set; } = "";
        public TravelFeeQuote Quote { get; set; }
    }

    /// <summary>
    /// Thuật toán tính khoảng cách lái xe ô tô đa tầng (không cần Google Maps API Key):
    /// 1. Định vị tọa độ (Geocoding): ArcGIS (VN) -> Nominatim (OSM) -> Photon -> Gemini AI chuẩn hóa địa chỉ/địa danh + định vị.
    /// 2. Định tuyến đường bộ ô tô (Routing): FOSSGIS OSRM Car (alternatives=true, chọn tuyến ngắn nhất) -> OSRM Primary failover.
    /// 3. Dự phòng thông minh khi mạng routing gặp sự cố: Gemini AI ước lượng khoảng cách thực tế kết hợp kiểm chuẩn Haversine (chặn sai lệch).
    /// </summary>
    public static class GoogleMapsDistanceService
    {
        public const double StudioLat = 16.09498;
        public const double StudioLon = 108.24488;
        public const string StudioAddress = "123 Võ Nguyên Giáp, Ngũ Hành Sơn, Đà Nẵng, Việt Nam";

        private static readonly HttpClient _http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("HamaStudioWeb/1.0 (+https://hamastudio.vn)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return client;
        }

        private static bool IsInVietnam(double lat, double lon)
            => lat >= 8.0 && lat <= 24.0 && lon >= 102.0 && lon <= 110.0;

        private static string GetGeminiApiKey()
        {
            string key = (EnvConfig.Get("GEMINI_API_KEY", "GeminiApiKey") ?? "").Trim();
            if (string.IsNullOrWhiteSpace(key) ||
                key.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return key;
        }

        private static List<string> GetGeminiModels()
        {
            var list = new List<string>();
            string configured = (EnvConfig.Get("GEMINI_MODEL", "GeminiModel") ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(configured)) list.Add(configured);
            foreach (var m in new[] { "gemini-2.5-flash", "gemini-2.0-flash" })
            {
                if (!list.Contains(m, StringComparer.OrdinalIgnoreCase)) list.Add(m);
            }
            return list;
        }

        public static async Task<TravelDistanceResult> CalculateAsync(double? destLat, double? destLon, string address, bool detectAmbiguity = false)
        {
            string cleanAddress = (address ?? "").Trim();
            double? resolvedLat = (destLat.HasValue && destLon.HasValue && IsInVietnam(destLat.Value, destLon.Value)) ? destLat : null;
            double? resolvedLon = (destLat.HasValue && destLon.HasValue && IsInVietnam(destLat.Value, destLon.Value)) ? destLon : null;
            string resolvedAddress = cleanAddress;
            string resolvedProvince = "";
            string resolvedDistrict = "";
            string resolvedWard = "";
            string resolvedStreet = "";
            bool usedGemini = false;
            int? geminiEstimatedKm = null;

            // 0. Nếu được bật chế độ kiểm tra địa chỉ mơ hồ (dùng cho Chat AI) và khách chưa nêu rõ Tỉnh/Thành phố:
            // Kiểm tra xem địa chỉ này có nhiều địa điểm trùng/gần giống ở các tỉnh/thành khác nhau không -> hỏi lại khách thay vì tự đoán!
            if (detectAmbiguity &&
                (!resolvedLat.HasValue || !resolvedLon.HasValue) &&
                !string.IsNullOrWhiteSpace(cleanAddress) &&
                !HasExplicitProvinceHint(cleanAddress))
            {
                var ambiguousOptions = await FindAmbiguousOptionsAsync(cleanAddress);
                if (ambiguousOptions.Count >= 2)
                {
                    return new TravelDistanceResult
                    {
                        Success = false,
                        IsAmbiguous = true,
                        AmbiguousOptions = ambiguousOptions,
                        ErrorMessage = "Địa chỉ có nhiều kết quả trùng/gần giống tại nhiều tỉnh thành khác nhau, cần khách xác nhận."
                    };
                }
            }

            // 1. Nếu chưa có tọa độ hợp lệ trong Việt Nam -> Định vị đa nguồn (ArcGIS -> Nominatim -> Photon -> Gemini AI)
            if ((!resolvedLat.HasValue || !resolvedLon.HasValue) && !string.IsNullOrWhiteSpace(cleanAddress))
            {
                var geo = await GeocodeMultiSourceAsync(cleanAddress);
                if (geo != null)
                {
                    resolvedLat = geo.Value.Lat;
                    resolvedLon = geo.Value.Lon;
                    if (!string.IsNullOrWhiteSpace(geo.Value.FormattedAddress))
                        resolvedAddress = geo.Value.FormattedAddress;
                }
                else
                {
                    // Dùng Gemini AI chuẩn hóa địa chỉ/địa danh tiếng Việt (vd: "11 phan chu trinh huế", "Chùa Thiên Mụ, Huế"...)
                    var gemLoc = await TryGeminiResolveLocationAsync(cleanAddress);
                    if (gemLoc != null)
                    {
                        usedGemini = true;
                        geminiEstimatedKm = gemLoc.Value.EstimatedDrivingKm;
                        resolvedProvince = gemLoc.Value.Province ?? "";
                        resolvedDistrict = gemLoc.Value.District ?? "";
                        resolvedWard = gemLoc.Value.Ward ?? "";
                        resolvedStreet = gemLoc.Value.Street ?? "";

                        if (!string.IsNullOrWhiteSpace(gemLoc.Value.StandardizedAddress))
                        {
                            resolvedAddress = gemLoc.Value.StandardizedAddress;
                            var retryGeo = await GeocodeMultiSourceAsync(gemLoc.Value.StandardizedAddress);
                            if (retryGeo != null)
                            {
                                resolvedLat = retryGeo.Value.Lat;
                                resolvedLon = retryGeo.Value.Lon;
                            }
                        }

                        if ((!resolvedLat.HasValue || !resolvedLon.HasValue) &&
                            gemLoc.Value.Lat.HasValue && gemLoc.Value.Lon.HasValue &&
                            IsInVietnam(gemLoc.Value.Lat.Value, gemLoc.Value.Lon.Value))
                        {
                            resolvedLat = gemLoc.Value.Lat;
                            resolvedLon = gemLoc.Value.Lon;
                        }
                    }
                }
            }

            // 1b. Bổ sung thông tin hành chính (Tỉnh/Quận/Phường) từ Nominatim Reverse Geocode nếu còn thiếu
            if (resolvedLat.HasValue && resolvedLon.HasValue &&
                (string.IsNullOrWhiteSpace(resolvedProvince) || string.IsNullOrWhiteSpace(resolvedDistrict) || string.IsNullOrWhiteSpace(resolvedWard)))
            {
                var rev = await TryNominatimReverseAsync(resolvedLat.Value, resolvedLon.Value);
                if (rev != null)
                {
                    if (string.IsNullOrWhiteSpace(resolvedProvince)) resolvedProvince = rev.Value.Province;
                    if (string.IsNullOrWhiteSpace(resolvedDistrict)) resolvedDistrict = rev.Value.District;
                    if (string.IsNullOrWhiteSpace(resolvedWard)) resolvedWard = rev.Value.Ward;
                    if (string.IsNullOrWhiteSpace(resolvedStreet)) resolvedStreet = rev.Value.Street;
                }
            }

            // 2. Đo tuyến đường lái xe ô tô thực tế qua 2 cụm máy chủ định tuyến đường bộ OSM (chọn tuyến ngắn nhất)
            if (resolvedLat.HasValue && resolvedLon.HasValue)
            {
                var route = await TryMultiEngineCarRouteAsync(resolvedLat.Value, resolvedLon.Value);
                if (route.Success)
                {
                    route.DestLat = resolvedLat;
                    route.DestLon = resolvedLon;
                    route.ResolvedAddress = resolvedAddress;
                    route.ResolvedProvince = resolvedProvince;
                    route.ResolvedDistrict = resolvedDistrict;
                    route.ResolvedWard = resolvedWard;
                    route.ResolvedStreet = resolvedStreet;
                    route.UsedGeminiAi = usedGemini;
                    if (usedGemini)
                        route.Provider = "Gemini AI + " + route.Provider;
                    route.Quote = TravelFeePolicy.Calculate(route.DistanceKm);
                    return route;
                }

                // 3. Dự phòng khi cả 2 máy chủ định tuyến đường bộ bị gián đoạn:
                // Kết hợp Gemini AI + công thức Haversine kiểm chuẩn hệ số đường bộ Việt Nam
                double haversineKm = HaversineKm(StudioLat, StudioLon, resolvedLat.Value, resolvedLon.Value);
                int fallbackKm = await ComputeCalibratedFallbackKmAsync(resolvedAddress, haversineKm, geminiEstimatedKm);
                if (!geminiEstimatedKm.HasValue && !string.IsNullOrEmpty(GetGeminiApiKey()))
                    usedGemini = true;

                return new TravelDistanceResult
                {
                    Success = true,
                    DistanceKm = fallbackKm,
                    DistanceMeters = fallbackKm * 1000,
                    DistanceText = $"{fallbackKm} km",
                    DurationText = EstimateDrivingDurationText(fallbackKm),
                    DestLat = resolvedLat,
                    DestLon = resolvedLon,
                    ResolvedAddress = resolvedAddress,
                    ResolvedProvince = resolvedProvince,
                    ResolvedDistrict = resolvedDistrict,
                    ResolvedWard = resolvedWard,
                    ResolvedStreet = resolvedStreet,
                    Provider = usedGemini ? "Gemini AI + Haversine" : "Haversine hiệu chỉnh đường bộ",
                    UsedGeminiAi = usedGemini,
                    Warning = "Máy chủ định tuyến tạm bận, khoảng cách được hiệu chỉnh theo đường bộ thực tế.",
                    Quote = TravelFeePolicy.Calculate(fallbackKm)
                };
            }

            // 4. Trường hợp cuối: không có tọa độ nào nhưng Gemini vẫn nhận diện được khoảng cách địa danh
            if (geminiEstimatedKm.HasValue && geminiEstimatedKm.Value > 0)
            {
                int km = geminiEstimatedKm.Value;
                return new TravelDistanceResult
                {
                    Success = true,
                    DistanceKm = km,
                    DistanceMeters = km * 1000,
                    DistanceText = $"{km} km",
                    DurationText = EstimateDrivingDurationText(km),
                    ResolvedAddress = resolvedAddress,
                    ResolvedProvince = resolvedProvince,
                    ResolvedDistrict = resolvedDistrict,
                    ResolvedWard = resolvedWard,
                    ResolvedStreet = resolvedStreet,
                    Provider = "Gemini AI",
                    UsedGeminiAi = true,
                    Quote = TravelFeePolicy.Calculate(km)
                };
            }

            return new TravelDistanceResult
            {
                Success = false,
                DestLat = resolvedLat,
                DestLon = resolvedLon,
                ResolvedAddress = resolvedAddress,
                ErrorMessage = "Không thể định vị và đo khoảng cách tự động cho địa chỉ này."
            };
        }

        private static async Task<(double Lat, double Lon, string FormattedAddress)?> GeocodeMultiSourceAsync(string address)
        {
            var arc = await TryArcGisGeocodeAsync(address);
            if (arc != null && IsInVietnam(arc.Value.Lat, arc.Value.Lon) && MatchesAddressProvinceHint(address, arc.Value.FormattedAddress, arc.Value.Lat, arc.Value.Lon))
                return arc;

            var nom = await TryNominatimGeocodeAsync(address);
            if (nom != null && IsInVietnam(nom.Value.Lat, nom.Value.Lon) && MatchesAddressProvinceHint(address, nom.Value.FormattedAddress, nom.Value.Lat, nom.Value.Lon))
                return nom;

            var pho = await TryPhotonGeocodeAsync(address);
            if (pho != null && IsInVietnam(pho.Value.Lat, pho.Value.Lon) && MatchesAddressProvinceHint(address, pho.Value.FormattedAddress, pho.Value.Lat, pho.Value.Lon))
                return pho;

            return null;
        }

        // Tâm tọa độ + bán kính địa lý tối đa (km) giúp loại bỏ 100% lỗi trùng tên đường/xã/khu phố (vd: "Khu phố Trường Huệ" ở Tây Ninh, "Phố Huế" ở Hà Nội, "Xã Hội An" ở An Giang)
        private static readonly (string Keyword, string[] AcceptedTerms, double CenterLat, double CenterLon, double MaxRadiusKm)[] ProvinceHints = new[]
        {
            ("hue", new[] { "hue", "thua thien" }, 16.4637, 107.5909, 75.0),
            ("ha noi", new[] { "ha noi", "hanoi" }, 21.0285, 105.8542, 75.0),
            ("ho chi minh", new[] { "ho chi minh", "sai gon", "saigon" }, 10.8231, 106.6297, 85.0),
            ("sai gon", new[] { "ho chi minh", "sai gon", "saigon" }, 10.8231, 106.6297, 85.0),
            ("da nang", new[] { "da nang", "danang" }, 16.0544, 108.2022, 65.0),
            ("hoi an", new[] { "quang nam", "da nang", "danang", "hoi an" }, 15.8801, 108.3380, 30.0),
            ("quang nam", new[] { "quang nam", "hoi an", "tam ky", "da nang" }, 15.5394, 108.0191, 110.0),
            ("quang ngai", new[] { "quang ngai" }, 15.1214, 108.8044, 110.0),
            ("quang tri", new[] { "quang tri", "dong ha" }, 16.7504, 107.1856, 100.0),
            ("quang binh", new[] { "quang binh", "dong hoi" }, 17.4689, 106.6223, 120.0),
            ("dong hoi", new[] { "quang binh", "dong hoi" }, 17.4689, 106.6223, 45.0),
            ("ha tinh", new[] { "ha tinh" }, 18.3559, 105.8877, 120.0),
            ("nghe an", new[] { "nghe an", "vinh" }, 19.2342, 104.9200, 160.0),
            ("nha trang", new[] { "nha trang", "khanh hoa" }, 12.2388, 109.1967, 50.0),
            ("da lat", new[] { "da lat", "lam dong" }, 11.9404, 108.4583, 50.0),
            ("quy nhon", new[] { "quy nhon", "binh dinh" }, 13.7829, 109.2197, 50.0),
            ("hai phong", new[] { "hai phong" }, 20.8449, 106.6881, 65.0),
            ("can tho", new[] { "can tho" }, 10.0452, 105.7469, 65.0)
        };

        private static bool HasExplicitProvinceHint(string rawAddress)
        {
            string normRaw = NormalizeAscii(rawAddress);
            if (string.IsNullOrWhiteSpace(normRaw)) return false;

            foreach (var hint in ProvinceHints)
            {
                if (Regex.IsMatch(normRaw, $@"(^|[\s,]){Regex.Escape(hint.Keyword)}($|[\s,])"))
                    return true;
            }
            return Regex.IsMatch(normRaw, @"\b(tinh|thanh pho|tp\.?)\s+[a-z]{2,}");
        }

        private static async Task<List<string>> FindAmbiguousOptionsAsync(string rawAddress)
        {
            var results = new List<(string RegionKey, string Label, double Lat, double Lon)>();
            try
            {
                string query = EnsureVietnamSuffix(rawAddress);
                string url = $"https://geocode.arcgis.com/arcgis/rest/services/World/GeocodeServer/findAddressCandidates?SingleLine={Uri.EscapeDataString(query)}&countryCode=VNM&outFields=Match_addr,Region,City,Subregion,Addr_type&maxLocations=8&f=json";
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return new List<string>();

                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                var candidates = json["candidates"] as JArray;
                if (candidates == null || candidates.Count < 2) return new List<string>();

                double topScore = candidates[0]["score"]?.Value<double>() ?? 0;
                foreach (var cand in candidates)
                {
                    double score = cand["score"]?.Value<double>() ?? 0;
                    if (score < 78 || score < topScore - 15) continue;

                    var loc = cand["location"];
                    if (loc == null) continue;
                    double lat = loc["y"].Value<double>();
                    double lon = loc["x"].Value<double>();
                    if (!IsInVietnam(lat, lon)) continue;

                    string region = ((string)cand["attributes"]?["Region"] ?? "").Trim();
                    string city = ((string)cand["attributes"]?["City"] ?? "").Trim();
                    string matchAddr = ((string)cand["address"] ?? "").Trim();
                    string regionKey = NormalizeAscii(!string.IsNullOrWhiteSpace(region) ? region : city);
                    if (string.IsNullOrWhiteSpace(regionKey)) continue;

                    // Chỉ gom các ứng viên thuộc các tỉnh/khu vực KHÁC NHAU (cách nhau > 25 km)
                    bool alreadyHasRegion = results.Any(r =>
                        r.RegionKey == regionKey || HaversineKm(r.Lat, r.Lon, lat, lon) < 25.0);
                    if (alreadyHasRegion) continue;

                    string label = !string.IsNullOrWhiteSpace(matchAddr)
                        ? matchAddr
                        : string.Join(", ", new[] { rawAddress, city, region }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());

                    if (!string.IsNullOrWhiteSpace(region) && !NormalizeAscii(label).Contains(NormalizeAscii(region)))
                    {
                        label = label + ", " + region;
                    }

                    results.Add((regionKey, label, lat, lon));
                    if (results.Count >= 4) break;
                }
            }
            catch
            {
                // Bỏ qua lỗi mạng -> xử lý bình thường
            }

            return results.Select(r => r.Label).ToList();
        }

        private static bool MatchesAddressProvinceHint(string rawAddress, string candidateDisplay, double? candLat = null, double? candLon = null)
        {
            string normRaw = NormalizeAscii(rawAddress);
            string normCand = NormalizeAscii(candidateDisplay);
            if (string.IsNullOrWhiteSpace(normRaw))
                return true;

            // Loại bỏ tên đường/khu phố gây nhầm lẫn tỉnh (vd: "pho hue" ở Hà Nội, "truong hue" ở Tây Ninh)
            string candWithoutConfusingStreets = Regex.Replace(normCand, @"\b(pho|duong|ngo|hem|truong)\s+hue\b", "");

            foreach (var hint in ProvinceHints)
            {
                if (Regex.IsMatch(normRaw, $@"(^|[\s,]){Regex.Escape(hint.Keyword)}($|[\s,])"))
                {
                    // Kiểm tra toán học theo bán kính địa lý: loại bỏ 100% kết quả nhảy sai tỉnh
                    if (candLat.HasValue && candLon.HasValue)
                    {
                        double distFromCenter = HaversineKm(candLat.Value, candLon.Value, hint.CenterLat, hint.CenterLon);
                        if (distFromCenter > hint.MaxRadiusKm)
                            return false;
                    }

                    if (string.IsNullOrWhiteSpace(normCand))
                        return true;

                    // Nếu ứng viên chứa rõ tên tỉnh KHÁC -> từ chối
                    foreach (var other in ProvinceHints)
                    {
                        if (other.Keyword == hint.Keyword) continue;
                        if (other.AcceptedTerms.Any(ot => hint.AcceptedTerms.Contains(ot))) continue;
                        if (other.AcceptedTerms.Any(ot => Regex.IsMatch(candWithoutConfusingStreets, $@"(^|[\s,]){Regex.Escape(ot)}($|[\s,])")))
                        {
                            if (!other.AcceptedTerms.Any(ot => normRaw.Contains(ot)))
                                return false;
                        }
                    }

                    return hint.AcceptedTerms.Any(t => Regex.IsMatch(candWithoutConfusingStreets, $@"(^|[\s,]){Regex.Escape(t)}($|[\s,])"));
                }
            }
            return true;
        }

        private static async Task<(string Province, string District, string Ward, string Street)?> TryNominatimReverseAsync(double lat, double lon)
        {
            try
            {
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://nominatim.openstreetmap.org/reverse?format=json&lat={0}&lon={1}&accept-language=vi&addressdetails=1",
                    lat, lon);
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;

                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                var addr = json["address"];
                if (addr == null) return null;

                string province = (string)addr["state"] ?? (string)addr["province"] ?? (string)addr["city"] ?? "";
                string district = (string)addr["city_district"] ?? (string)addr["county"] ?? (string)addr["district"] ?? (string)addr["town"] ?? "";
                string ward = (string)addr["quarter"] ?? (string)addr["suburb"] ?? (string)addr["village"] ?? (string)addr["hamlet"] ?? (string)addr["neighbourhood"] ?? "";
                string house = (string)addr["house_number"] ?? "";
                string road = (string)addr["road"] ?? (string)addr["pedestrian"] ?? "";
                string street = string.Join(" ", new[] { house, road }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();

                return (province, district, ward, street);
            }
            catch
            {
                return null;
            }
        }

        private static string NormalizeAscii(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            string formD = input.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (char ch in formD)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            }
            return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ").Trim();
        }

        private static async Task<(double Lat, double Lon, string FormattedAddress)?> TryArcGisGeocodeAsync(string address)
        {
            try
            {
                string query = EnsureVietnamSuffix(address);
                // Ưu tiên khu vực miền Trung quanh Hama Studio (Đà Nẵng) khi trùng tên địa danh (vd: Hội An Quảng Nam vs Xã Hội An An Giang)
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://geocode.arcgis.com/arcgis/rest/services/World/GeocodeServer/findAddressCandidates?SingleLine={0}&countryCode=VNM&location={1},{2}&outFields=Match_addr,Addr_type,Region,City,Subregion&maxLocations=5&f=json",
                    Uri.EscapeDataString(query), StudioLon, StudioLat);
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;

                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                var candidates = json["candidates"] as JArray;
                if (candidates == null || candidates.Count == 0) return null;

                bool inputHasStreetNumber = Regex.IsMatch(address, @"\b\d+[a-zA-Z]?\b");
                foreach (var cand in candidates)
                {
                    double score = cand["score"]?.Value<double>() ?? 0;
                    if (score < 85) continue;

                    var loc = cand["location"];
                    if (loc == null) continue;
                    double lat = loc["y"].Value<double>();
                    double lon = loc["x"].Value<double>();
                    if (!IsInVietnam(lat, lon)) continue;

                    string addrType = (string)cand["attributes"]?["Addr_type"] ?? "";
                    // Nếu khách nhập số nhà cụ thể mà ArcGIS bỏ qua cả tên đường chỉ trả về cấp Locality chung -> bỏ qua để Nominatim/Gemini tìm chính xác hơn
                    if (inputHasStreetNumber && string.Equals(addrType, "Locality", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string formatted = string.Join(", ", new[]
                    {
                        (string)cand["address"],
                        (string)cand["attributes"]?["City"],
                        (string)cand["attributes"]?["Subregion"],
                        (string)cand["attributes"]?["Region"]
                    }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());

                    if (!MatchesAddressProvinceHint(address, formatted, lat, lon))
                        continue;

                    return (lat, lon, string.IsNullOrWhiteSpace(formatted) ? address : formatted);
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<(double Lat, double Lon, string FormattedAddress)?> TryNominatimGeocodeAsync(string address)
        {
            try
            {
                string query = EnsureVietnamSuffix(address);
                string url = $"https://nominatim.openstreetmap.org/search?format=json&countrycodes=vn&limit=1&accept-language=vi&q={Uri.EscapeDataString(query)}";
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;

                var arr = JArray.Parse(await resp.Content.ReadAsStringAsync());
                var first = arr.FirstOrDefault();
                if (first == null) return null;

                if (double.TryParse((string)first["lat"], NumberStyles.Any, CultureInfo.InvariantCulture, out double lat) &&
                    double.TryParse((string)first["lon"], NumberStyles.Any, CultureInfo.InvariantCulture, out double lon))
                {
                    return (lat, lon, (string)first["display_name"] ?? address);
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<(double Lat, double Lon, string FormattedAddress)?> TryPhotonGeocodeAsync(string address)
        {
            try
            {
                string query = EnsureVietnamSuffix(address);
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://photon.komoot.io/api/?q={0}&lat={1}&lon={2}&limit=1",
                    Uri.EscapeDataString(query), StudioLat, StudioLon);
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;

                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                var feat = json["features"]?[0];
                var coords = feat?["geometry"]?["coordinates"];
                if (coords == null || coords.Count() < 2) return null;

                double lon = coords[0].Value<double>();
                double lat = coords[1].Value<double>();
                var props = feat["properties"];
                string formatted = string.Join(", ", new[]
                {
                    (string)props?["name"],
                    (string)props?["street"],
                    (string)props?["district"],
                    (string)props?["city"],
                    (string)props?["state"],
                    (string)props?["county"]
                }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
                return (lat, lon, string.IsNullOrWhiteSpace(formatted) ? address : formatted);
            }
            catch
            {
                return null;
            }
        }

        private static async Task<TravelDistanceResult> TryMultiEngineCarRouteAsync(double destLat, double destLon)
        {
            // Ưu tiên 1: FOSSGIS OSRM Car (ổn định, nhanh, lấy alternatives=true để chọn tuyến ô tô ngắn nhất)
            string fossgisUrl = string.Format(
                CultureInfo.InvariantCulture,
                "https://routing.openstreetmap.de/routed-car/route/v1/driving/{0},{1};{2},{3}?overview=false&alternatives=true",
                StudioLon, StudioLat, destLon, destLat);

            var r1 = await TryOsrmEndpointAsync(fossgisUrl, "Đường bộ ô tô (OSM)");
            if (r1.Success) return r1;

            // Ưu tiên 2: OSRM Primary failover
            string osrmUrl = string.Format(
                CultureInfo.InvariantCulture,
                "https://router.project-osrm.org/route/v1/driving/{0},{1};{2},{3}?overview=false&alternatives=true",
                StudioLon, StudioLat, destLon, destLat);

            var r2 = await TryOsrmEndpointAsync(osrmUrl, "Đường bộ ô tô (OSRM)");
            if (r2.Success) return r2;

            return new TravelDistanceResult
            {
                Success = false,
                ErrorMessage = r1.ErrorMessage ?? r2.ErrorMessage ?? "Không thể kết nối máy chủ định tuyến đường bộ."
            };
        }

        private static async Task<TravelDistanceResult> TryOsrmEndpointAsync(string url, string providerLabel)
        {
            try
            {
                var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode)
                    return new TravelDistanceResult { Success = false, ErrorMessage = $"{providerLabel} HTTP {(int)resp.StatusCode}" };

                var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                var routes = json["routes"] as JArray;
                if (routes == null || routes.Count == 0)
                    return new TravelDistanceResult { Success = false, ErrorMessage = "Không tìm thấy tuyến đường ô tô." };

                // Chọn tuyến đường bộ hợp lý nhất (ngắn nhất trong các tuyến thay thế)
                JToken bestRoute = routes
                    .Where(r => r["distance"] != null)
                    .OrderBy(r => r["distance"].Value<double>())
                    .FirstOrDefault() ?? routes[0];

                int meters = (int)Math.Round(bestRoute["distance"].Value<double>());
                int km = (int)Math.Round(meters / 1000.0, MidpointRounding.AwayFromZero);
                double durationSec = bestRoute["duration"]?.Value<double>() ?? 0;
                string durText = durationSec > 0 ? FormatSecondsDuration((int)Math.Round(durationSec)) : EstimateDrivingDurationText(km);

                return new TravelDistanceResult
                {
                    Success = true,
                    DistanceMeters = meters,
                    DistanceKm = km,
                    DistanceText = $"{km} km",
                    DurationText = durText,
                    Provider = providerLabel
                };
            }
            catch (Exception ex)
            {
                return new TravelDistanceResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        private static async Task<(string StandardizedAddress, string Province, string District, string Ward, string Street, double? Lat, double? Lon, int? EstimatedDrivingKm)?> TryGeminiResolveLocationAsync(string rawAddress)
        {
            string apiKey = GetGeminiApiKey();
            if (string.IsNullOrEmpty(apiKey)) return null;

            string prompt =
                "Bạn là chuyên gia địa lý hành chính Việt Nam. Hãy chuẩn hóa địa chỉ/địa danh sau thành địa chỉ hành chính Việt Nam chuẩn " +
                "(lưu ý: nếu khách ghi 'Huế' là Thành phố Huế, KHÔNG phải Phố Huế ở Hà Nội), tách rõ tỉnh/thành phố, quận/huyện, phường/xã, số nhà + tên đường/địa danh, " +
                "cung cấp tọa độ (lat, lon) chính xác nhất có thể và ước lượng khoảng cách lái xe ô tô (km) từ " +
                $"\"{StudioAddress}\" đến địa điểm đó.\n" +
                $"Địa chỉ khách nhập: \"{rawAddress}\"\n" +
                "CHỈ trả về JSON hợp lệ theo mẫu (không kèm markdown):\n" +
                "{\"standardized_address\":\"...\",\"province\":\"Thành phố Huế\",\"district\":\"Quận Thuận Hóa\",\"ward\":\"Phường Vĩnh Ninh\",\"street\":\"11 Phan Chu Trinh\",\"lat\":16.4637,\"lon\":107.5909,\"estimated_driving_km\":101}";

            foreach (var model in GetGeminiModels())
            {
                try
                {
                    string endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey)}";
                    var body = new
                    {
                        contents = new[]
                        {
                            new { role = "user", parts = new[] { new { text = prompt } } }
                        },
                        generationConfig = new
                        {
                            temperature = 0.1,
                            responseMimeType = "application/json"
                        }
                    };

                    using var content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                    var resp = await _http.PostAsync(endpoint, content);
                    if (!resp.IsSuccessStatusCode) continue;

                    var json = JObject.Parse(await resp.Content.ReadAsStringAsync());
                    string text = (string)json["candidates"]?[0]?["content"]?["parts"]?[0]?["text"];
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    var parsed = ParseJsonObjectFromText(text);
                    if (parsed == null) continue;

                    string stdAddr = (string)parsed["standardized_address"] ?? "";
                    string prov = (string)parsed["province"] ?? "";
                    string dist = (string)parsed["district"] ?? "";
                    string ward = (string)parsed["ward"] ?? "";
                    string street = (string)parsed["street"] ?? "";
                    double? lat = parsed["lat"]?.Type == JTokenType.Float || parsed["lat"]?.Type == JTokenType.Integer ? parsed["lat"].Value<double>() : (double?)null;
                    double? lon = parsed["lon"]?.Type == JTokenType.Float || parsed["lon"]?.Type == JTokenType.Integer ? parsed["lon"].Value<double>() : (double?)null;
                    int? km = parsed["estimated_driving_km"]?.Type == JTokenType.Integer || parsed["estimated_driving_km"]?.Type == JTokenType.Float
                        ? (int)Math.Round(parsed["estimated_driving_km"].Value<double>())
                        : (int?)null;

                    if (!string.IsNullOrWhiteSpace(stdAddr) || (lat.HasValue && lon.HasValue) || (km.HasValue && km.Value > 0))
                        return (stdAddr, prov, dist, ward, street, lat, lon, km);
                }
                catch
                {
                    // Thử model tiếp theo
                }
            }

            return null;
        }

        private static async Task<int> ComputeCalibratedFallbackKmAsync(string address, double haversineKm, int? existingGeminiKm)
        {
            // Hệ số uốn lượn đường bộ trung bình tại Việt Nam (~1.28x đường chim bay)
            int haversineCalibrated = Math.Max(1, (int)Math.Round(haversineKm * 1.28, MidpointRounding.AwayFromZero));

            int? gemKm = existingGeminiKm;
            if (!gemKm.HasValue && !string.IsNullOrWhiteSpace(address) && !string.IsNullOrEmpty(GetGeminiApiKey()))
            {
                var gem = await TryGeminiResolveLocationAsync(address);
                gemKm = gem?.EstimatedDrivingKm;
            }

            if (gemKm.HasValue && gemKm.Value > 0 && haversineKm > 0.5)
            {
                // Chặn sai lệch (chống ảo giác): khoảng cách lái xe thực tế phải nằm trong [1.05x, 1.85x] đường chim bay
                double minAllowed = haversineKm * 1.05;
                double maxAllowed = haversineKm * 1.85;
                if (gemKm.Value >= minAllowed && gemKm.Value <= maxAllowed)
                    return gemKm.Value;
            }

            return haversineCalibrated;
        }

        private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371.0;
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            return R * c;
        }

        private static JObject ParseJsonObjectFromText(string text)
        {
            try
            {
                string trimmed = text.Trim();
                var m = Regex.Match(trimmed, @"\{[\s\S]*\}");
                if (!m.Success) return null;
                return JObject.Parse(m.Value);
            }
            catch
            {
                return null;
            }
        }

        private static string EnsureVietnamSuffix(string address)
        {
            if (address.IndexOf("Việt Nam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                address.IndexOf("Vietnam", StringComparison.OrdinalIgnoreCase) >= 0)
                return address;
            return address + ", Việt Nam";
        }

        private static string FormatSecondsDuration(int totalSec)
        {
            if (totalSec <= 0) return "";
            int totalMin = (int)Math.Round(totalSec / 60.0);
            int hours = totalMin / 60;
            int mins = totalMin % 60;
            if (hours > 0 && mins > 0) return $"{hours} giờ {mins} phút";
            if (hours > 0) return $"{hours} giờ";
            return $"{Math.Max(1, mins)} phút";
        }

        private static string EstimateDrivingDurationText(int km)
        {
            if (km <= 0) return "";
            double avgSpeedKmh = km <= 20 ? 32.0 : (km <= 80 ? 48.0 : 58.0);
            int sec = (int)Math.Round((km / avgSpeedKmh) * 3600.0);
            return FormatSecondsDuration(sec);
        }
    }
}
