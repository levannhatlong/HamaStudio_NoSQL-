(function () {
    'use strict';

    var STUDIO_ADDRESS_TEXT = 'Hama Studio - 123 Võ Nguyên Giáp, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng';
    var STUDIO_COORDS = { lat: 16.09498, lon: 108.24488 };
    var SLOTS = ['08:00', '10:00', '14:00', '16:00', '19:00'];
    var TRAVEL_FEE_CONFIRMATION_THRESHOLD = 1000000;
    var AUTOMATIC_TRAVEL_PRICING_DISTANCE_LIMIT_KM = 200;

    var PROVINCE_ALIASES = {
        'hcm': 'ho chi minh', 'tphcm': 'ho chi minh', 'tp hcm': 'ho chi minh', 'sai gon': 'ho chi minh', 'saigon': 'ho chi minh', 'sg': 'ho chi minh',
        'hn': 'ha noi', 'hanoi': 'ha noi',
        'dn': 'da nang', 'danang': 'da nang',
        'thua thien hue': 'hue', 'tt hue': 'hue', 'tthue': 'hue', 'hue': 'hue',
        'hp': 'hai phong', 'haiphong': 'hai phong',
        'ct': 'can tho', 'cantho': 'can tho',
        'vung tau': 'ba ria vung tau', 'ba ria': 'ba ria vung tau', 'brvt': 'ba ria vung tau',
        'da lat': 'lam dong', 'dalat': 'lam dong',
        'nha trang': 'khanh hoa', 'nhatrang': 'khanh hoa',
        'hoi an': 'quang nam', 'hoian': 'quang nam',
        'quy nhon': 'binh dinh', 'quynhon': 'binh dinh',
        'phan thiet': 'binh thuan', 'vinh': 'nghe an', 'ha long': 'quang ninh',
        'phu quoc': 'kien giang', 'buon ma thuot': 'dak lak', 'pleiku': 'gia lai',
        'bien hoa': 'dong nai', 'thu dau mot': 'binh duong'
    };

    var state = {
        initialized: false,
        catalogLoaded: false,
        services: [],
        selectedService: null,
        selectedAddonIds: [],
        locationMode: 'studio', // 'studio' | 'outdoor'
        distanceKm: 0,
        distanceCalculated: false,
        calculatedAddress: '',
        distanceRequestId: 0,
        travelFee: 0,
        manualTravelFee: false,
        requiresSeparateTravelFeeAgreement: false,
        selectedDate: '',
        selectedSlot: '',
        payMode: 'DatCoc', // 'DatCoc' | 'ThanhToanHet' | 'ChuaThanhToan'
        provinces: [],
        provinceCache: {},
        provincesPromise: null,
        autoFillTimer: null,
        autoFillRequestId: 0,
        lastAutoGeocode: null,
        userTouchedDistrictOrWard: false
    };

    function $(id) { return document.getElementById(id); }

    function fmtMoney(n) {
        return new Intl.NumberFormat('vi-VN').format(Math.round(n || 0)) + ' ₫';
    }

    function escHtml(str) {
        return String(str || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function normalizeText(str) {
        if (!str) return '';
        return str.toLowerCase()
            .normalize('NFD')
            .replace(/[\u0300-\u036f]/g, '')
            .replace(/đ/g, 'd')
            .replace(/['’`.,\-–—()]/g, ' ')
            .replace(/\s+/g, ' ')
            .trim();
    }

    function stripAdminPrefix(normStr, level) {
        if (!normStr) return '';
        var s = normStr;
        if (level === 'province') s = s.replace(/^(thanh pho|tp|tinh)\s+/, '');
        else if (level === 'district') { s = s.replace(/^(thanh pho|tp|thi xa|tx|quan|q|huyen|h)\s+/, ''); s = s.replace(/^q(\d+)$/, '$1'); }
        else if (level === 'ward') { s = s.replace(/^(phuong|p|xa|x|thi tran|tt)\s+/, ''); s = s.replace(/^p(\d+)$/, '$1'); }
        if (/^0+\d+$/.test(s)) s = String(parseInt(s, 10));
        return s.trim();
    }

    function normalizeVnPhone(raw) {
        if (!raw) return '';
        var cleaned = raw.trim().replace(/[\s.\-()]/g, '');
        if (cleaned.indexOf('+84') === 0) cleaned = '0' + cleaned.slice(3);
        else if (cleaned.indexOf('84') === 0 && cleaned.length === 11) cleaned = '0' + cleaned.slice(2);
        return cleaned;
    }

    function validateVnPhone(raw) {
        var norm = normalizeVnPhone(raw);
        if (!norm) return { valid: false, message: 'Vui lòng nhập số điện thoại liên hệ.' };
        if (!/^\d+$/.test(norm)) return { valid: false, message: 'Số điện thoại chỉ được chứa chữ số.' };
        if (!/^0(3|5|7|8|9)\d{8}$/.test(norm)) {
            return { valid: false, message: 'Số điện thoại di động Việt Nam phải gồm 10 chữ số (đầu 03, 05, 07, 08, 09).' };
        }
        return { valid: true, normalized: norm };
    }

    function showAlert(type, html) {
        var box = $('mb-alert');
        if (!box) return;
        box.className = 'mb-alert ' + type;
        box.innerHTML = html;
        box.style.display = 'block';
        box.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }

    function hideAlert() {
        var box = $('mb-alert');
        if (box) box.style.display = 'none';
    }

    function resolveImageUrl(link) {
        if (!link) return 'https://images.unsplash.com/photo-1519225421980-715cb0215aed?w=300';
        if (link.indexOf('http://') === 0 || link.indexOf('https://') === 0 || link.indexOf('/') === 0) return link;
        return '/Content/Images/' + link;
    }

    function formatDateVi(iso) {
        if (!iso || iso.indexOf('-') === -1) return '—';
        var p = iso.split('-');
        if (p.length !== 3) return iso;
        return p[2] + '/' + p[1] + '/' + p[0];
    }

    function getTodayIso() {
        var d = new Date();
        var mm = String(d.getMonth() + 1).padStart(2, '0');
        var dd = String(d.getDate()).padStart(2, '0');
        return d.getFullYear() + '-' + mm + '-' + dd;
    }

    // ─── CATALOG & PACKAGES ─────────────────────────────────────────
    function loadCatalog(force) {
        if (state.catalogLoaded && !force) return Promise.resolve();
        var listEl = $('mb-pkg-list');
        if (listEl) listEl.innerHTML = '<div class="mb-hint">Đang tải gói chụp...</div>';

        return fetch('/Admin/GetBookingFormCatalog')
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (!res || !res.success) return;
                state.services = res.services || [];
                state.catalogLoaded = true;
                renderPackages();
            })
            .catch(function () {
                if (listEl) listEl.innerHTML = '<div class="mb-hint err">Không thể tải gói chụp.</div>';
            });
    }

    function renderPackages() {
        var listEl = $('mb-pkg-list');
        if (!listEl) return;
        var kw = normalizeText(($('mb-pkg-search') && $('mb-pkg-search').value) || '');

        var items = state.services.filter(function (s) {
            if (!kw) return true;
            return normalizeText(s.TenDichVu + ' ' + (s.MoTa || '')).indexOf(kw) > -1;
        });

        if (!items.length) {
            listEl.innerHTML = '<div class="mb-hint">Không tìm thấy gói chụp.</div>';
            return;
        }

        var html = '';
        items.forEach(function (s) {
            var selected = state.selectedService && state.selectedService.MaDichVu === s.MaDichVu;
            html += '<button type="button" class="mb-pkg-card' + (selected ? ' selected' : '') + '" data-pkg-id="' + s.MaDichVu + '">';
            html += '<img class="mb-pkg-thumb" src="' + escHtml(resolveImageUrl(s.LinkAnhDaiDien)) + '" onerror="this.src=\'https://images.unsplash.com/photo-1519225421980-715cb0215aed?w=300\'" alt="' + escHtml(s.TenDichVu) + '" />';
            html += '<div class="mb-pkg-body">';
            html += '<div class="mb-pkg-name">' + escHtml(s.TenDichVu) + '</div>';
            html += '<div class="mb-pkg-desc">' + escHtml(s.MoTa || '') + '</div>';
            html += '<div class="mb-pkg-meta"><span>' + fmtMoney(s.GiaTien) + '</span><span class="mb-pkg-slot-tag">' + (s.GioiHanTho || 1) + ' ekip/slot</span></div>';
            html += '</div></button>';
        });
        listEl.innerHTML = html;

        listEl.querySelectorAll('.mb-pkg-card').forEach(function (btn) {
            btn.addEventListener('click', function () {
                var id = parseInt(this.getAttribute('data-pkg-id'), 10);
                selectPackage(id);
            });
        });
    }

    function selectPackage(serviceId) {
        var found = state.services.find(function (s) { return s.MaDichVu === serviceId; }) || null;
        state.selectedService = found;
        state.selectedAddonIds = [];
        renderPackages();
        renderAddons();
        updateSummary();
        refreshSlots();
    }

    function renderAddons() {
        var wrap = $('mb-addons-wrap');
        if (!wrap) return;
        if (!state.selectedService) {
            wrap.innerHTML = '<div class="mb-hint">Chọn gói chụp để xem dịch vụ đi kèm.</div>';
            return;
        }
        var addons = state.selectedService.DichVuBoSungs || [];
        if (!addons.length) {
            wrap.innerHTML = '<div class="mb-hint">Không có dịch vụ bổ sung.</div>';
            return;
        }

        var html = '<div class="mb-addon-grid">';
        addons.forEach(function (a) {
            var checked = state.selectedAddonIds.indexOf(a.MaDVBS) > -1 ? ' checked' : '';
            html += '<label class="mb-addon-item">';
            html += '<input type="checkbox" class="mb-addon-cb" value="' + a.MaDVBS + '"' + checked + ' />';
            html += '<div>';
            html += '<div class="mb-addon-name">' + escHtml(a.TenDVBS) + '</div>';
            if (a.MoTa) html += '<div class="mb-addon-desc">' + escHtml(a.MoTa) + '</div>';
            html += '<div class="mb-addon-price">+' + fmtMoney(a.GiaTien) + '</div>';
            html += '</div></label>';
        });
        html += '</div>';
        wrap.innerHTML = html;

        wrap.querySelectorAll('.mb-addon-cb').forEach(function (cb) {
            cb.addEventListener('change', function () {
                var id = parseInt(this.value, 10);
                if (this.checked) {
                    if (state.selectedAddonIds.indexOf(id) === -1) state.selectedAddonIds.push(id);
                } else {
                    state.selectedAddonIds = state.selectedAddonIds.filter(function (x) { return x !== id; });
                }
                updateSummary();
            });
        });
    }

    // ─── LOCATION & PROVINCES & DISTANCE ────────────────────────────
    function ensureProvincesLoaded() {
        if (state.provincesPromise) return state.provincesPromise;
        state.provincesPromise = fetch('https://provinces.open-api.vn/api/p/')
            .then(function (r) { return r.json(); })
            .then(function (data) {
                state.provinces = data || [];
                var sel = $('mb-tinh');
                if (sel) {
                    var html = '<option value="">-- Tỉnh/Thành phố --</option>';
                    state.provinces.forEach(function (p) {
                        html += '<option value="' + p.code + '" data-name="' + escHtml(p.name) + '">' + escHtml(p.name) + '</option>';
                    });
                    sel.innerHTML = html;
                }
                return state.provinces;
            })
            .catch(function () { return []; });
        return state.provincesPromise;
    }

    function getProvinceDepth3(code) {
        if (!code) return Promise.resolve(null);
        if (state.provinceCache[code]) return Promise.resolve(state.provinceCache[code]);
        return fetch('https://provinces.open-api.vn/api/p/' + encodeURIComponent(code) + '?depth=3')
            .then(function (r) { return r.json(); })
            .then(function (d) { state.provinceCache[code] = d; return d; })
            .catch(function () { return null; });
    }

    function loadDistricts(provinceCode) {
        var quanEl = $('mb-quan');
        var phuongEl = $('mb-phuong');
        if (phuongEl) {
            phuongEl.innerHTML = '<option value="">-- Phường/Xã --</option>';
            phuongEl.disabled = true;
        }
        if (!quanEl) return Promise.resolve(null);
        if (!provinceCode) {
            quanEl.innerHTML = '<option value="">-- Quận/Huyện --</option>';
            quanEl.disabled = true;
            return Promise.resolve(null);
        }
        return getProvinceDepth3(provinceCode).then(function (data) {
            var html = '<option value="">-- Quận/Huyện --</option>';
            ((data && data.districts) || []).forEach(function (d) {
                html += '<option value="' + d.code + '" data-name="' + escHtml(d.name) + '">' + escHtml(d.name) + '</option>';
            });
            quanEl.innerHTML = html;
            quanEl.disabled = false;
            return data;
        });
    }

    function loadWards(provinceCode, districtCode) {
        var phuongEl = $('mb-phuong');
        if (!phuongEl) return Promise.resolve([]);
        if (!districtCode) {
            phuongEl.innerHTML = '<option value="">-- Phường/Xã --</option>';
            phuongEl.disabled = true;
            return Promise.resolve([]);
        }
        var cached = state.provinceCache[provinceCode];
        var dist = cached && (cached.districts || []).find(function (d) { return String(d.code) === String(districtCode); });
        if (dist && dist.wards && dist.wards.length) {
            var html = '<option value="">-- Phường/Xã --</option>';
            dist.wards.forEach(function (w) {
                html += '<option value="' + w.code + '" data-name="' + escHtml(w.name) + '">' + escHtml(w.name) + '</option>';
            });
            phuongEl.innerHTML = html;
            phuongEl.disabled = false;
            return Promise.resolve(dist.wards);
        }
        return fetch('https://provinces.open-api.vn/api/d/' + encodeURIComponent(districtCode) + '?depth=2')
            .then(function (r) { return r.json(); })
            .then(function (data) {
                var wards = (data && data.wards) || [];
                var html = '<option value="">-- Phường/Xã --</option>';
                wards.forEach(function (w) {
                    html += '<option value="' + w.code + '" data-name="' + escHtml(w.name) + '">' + escHtml(w.name) + '</option>';
                });
                phuongEl.innerHTML = html;
                phuongEl.disabled = false;
                return wards;
            })
            .catch(function () { return []; });
    }

    function showAddrHint(html, isOk) {
        var el = $('mb-addr-hint');
        if (!el) return;
        el.innerHTML = html;
        el.className = isOk ? 'mb-hint ok' : 'mb-hint';
        el.style.display = 'block';
    }

    function hideAddrHint() {
        var el = $('mb-addr-hint');
        if (el) el.style.display = 'none';
    }

    function matchProvince(raw) {
        if (!raw || !state.provinces.length) return null;
        var norm = normalizeText(raw);
        if (!norm || norm === 'viet nam' || norm === 'vietnam' || norm === 'vn') return null;
        var stripped = stripAdminPrefix(norm, 'province');
        var aliased = PROVINCE_ALIASES[norm] || PROVINCE_ALIASES[stripped] || stripped;
        for (var i = 0; i < state.provinces.length; i++) {
            var pCore = stripAdminPrefix(normalizeText(state.provinces[i].name), 'province');
            if (pCore === aliased || pCore === stripped || normalizeText(state.provinces[i].name) === norm) {
                return state.provinces[i];
            }
        }
        return null;
    }

    function matchAdminList(candidates, list, level) {
        if (!candidates || !list || !list.length) return null;
        var cleanCands = candidates
            .filter(Boolean)
            .map(function (c) {
                var norm = normalizeText(c);
                return { raw: c, norm: norm, core: stripAdminPrefix(norm, level) };
            })
            .filter(function (c) { return c.core.length > 0; });

        for (var i = 0; i < cleanCands.length; i++) {
            var c = cleanCands[i];
            for (var j = 0; j < list.length; j++) {
                var item = list[j];
                var itemNorm = normalizeText(item.name);
                var itemCore = stripAdminPrefix(itemNorm, level);
                if (itemCore === c.core || itemNorm === c.norm) return item;
            }
        }
        for (var k = 0; k < cleanCands.length; k++) {
            var c2 = cleanCands[k];
            if (/^\d+$/.test(c2.core) || c2.core.length < 3) continue;
            for (var m = 0; m < list.length; m++) {
                var item2 = list[m];
                var itemCore2 = stripAdminPrefix(normalizeText(item2.name), level);
                if (/^\d+$/.test(itemCore2) || itemCore2.length < 3) continue;
                if (itemCore2.indexOf(c2.core) > -1 || c2.core.indexOf(itemCore2) > -1) return item2;
            }
        }
        return null;
    }

    function parseAddressFromInput(rawText) {
        var result = {
            raw: (rawText || '').trim(),
            segments: [],
            detectedProvince: null,
            provinceSegmentIndex: -1,
            trailingNoCommaProvinceText: ''
        };
        if (!result.raw) return result;

        var segments = result.raw.split(',').map(function (s) { return s.trim(); }).filter(Boolean);
        while (segments.length > 1) {
            var lastNorm = normalizeText(segments[segments.length - 1]);
            if (lastNorm === 'viet nam' || lastNorm === 'vietnam' || lastNorm === 'vn') segments.pop();
            else break;
        }
        result.segments = segments;

        if (segments.length >= 2) {
            for (var i = segments.length - 1; i >= 1; i--) {
                var segNorm = normalizeText(segments[i]);
                if (/^(duong|pho|ngo|hem|kiet|so)\s+/.test(segNorm)) continue;
                var matched = matchProvince(segments[i]);
                if (matched) {
                    result.detectedProvince = matched;
                    result.provinceSegmentIndex = i;
                    return result;
                }
            }
        }

        if (segments.length === 1 && state.provinces.length > 0) {
            var fullNorm = normalizeText(segments[0]);
            var forbidden = { duong: 1, pho: 1, ngo: 1, hem: 1, kiet: 1, so: 1, to: 1, ap: 1, khu: 1, cau: 1, cong: 1, vien: 1 };
            var patterns = [];
            state.provinces.forEach(function (p) {
                var core = stripAdminPrefix(normalizeText(p.name), 'province');
                if (core.length >= 3) patterns.push({ text: core, province: p });
                var fullP = normalizeText(p.name);
                if (fullP !== core) patterns.push({ text: fullP, province: p });
            });
            Object.keys(PROVINCE_ALIASES).forEach(function (alias) {
                if (alias.length >= 3) {
                    var p = matchProvince(alias);
                    if (p) patterns.push({ text: alias, province: p });
                }
            });
            patterns.sort(function (a, b) { return b.text.length - a.text.length; });

            for (var idx = 0; idx < patterns.length; idx++) {
                var pat = patterns[idx];
                if (fullNorm.slice(-(pat.text.length + 1)) === (' ' + pat.text) && fullNorm.length > pat.text.length + 2) {
                    var prefixPart = fullNorm.slice(0, fullNorm.length - pat.text.length).trim();
                    var prefixWords = prefixPart.split(' ');
                    var lastWordBefore = prefixWords[prefixWords.length - 1];
                    if (!forbidden[lastWordBefore]) {
                        result.detectedProvince = pat.province;
                        result.trailingNoCommaProvinceText = pat.text;
                        return result;
                    }
                }
            }
        }
        return result;
    }

    function cleanStreetFromAddress(rawAddress, tinhName, quanName, phuongName) {
        if (!rawAddress) return '';
        var trimmed = rawAddress.trim();
        var parts = trimmed.split(',').map(function (s) { return s.trim(); }).filter(Boolean);
        var tinhCore = stripAdminPrefix(normalizeText(tinhName), 'province');
        var quanCore = stripAdminPrefix(normalizeText(quanName), 'district');
        var phuongCore = stripAdminPrefix(normalizeText(phuongName), 'ward');

        function isAdminPart(seg) {
            var norm = normalizeText(seg);
            if (!norm || norm === 'viet nam' || norm === 'vietnam' || norm === 'vn') return true;
            if (/^(duong|pho|ngo|hem|kiet|so)\s+/.test(norm)) return false;
            var pCore = stripAdminPrefix(norm, 'province');
            var pAliased = PROVINCE_ALIASES[norm] || PROVINCE_ALIASES[pCore] || pCore;
            if (tinhCore && (pCore === tinhCore || pAliased === tinhCore)) return true;
            var dCore = stripAdminPrefix(norm, 'district');
            if (quanCore && (dCore === quanCore || norm === normalizeText(quanName))) return true;
            var wCore = stripAdminPrefix(norm, 'ward');
            if (phuongCore && (wCore === phuongCore || norm === normalizeText(phuongName))) return true;
            return false;
        }

        if (parts.length >= 2) {
            while (parts.length > 1 && isAdminPart(parts[parts.length - 1])) parts.pop();
            return parts.join(', ');
        }

        var parsed = parseAddressFromInput(trimmed);
        if (parsed.trailingNoCommaProvinceText) {
            var words = trimmed.split(/\s+/);
            var suffixCount = parsed.trailingNoCommaProvinceText.split(' ').length;
            if (words.length > suffixCount) {
                return words.slice(0, words.length - suffixCount).join(' ').replace(/[,\s]+$/, '');
            }
        }
        return trimmed;
    }

    function pickBestArcGisCandidate(candidates, preferredProvince) {
        if (!candidates || !candidates.length) return null;
        if (!preferredProvince || candidates.length === 1) return candidates[0];

        var prefCore = stripAdminPrefix(normalizeText(preferredProvince.name), 'province');
        var topScore = candidates[0].score || 0;
        var nearTop = candidates.filter(function (c) { return (c.score || 0) >= topScore - 5; });
        var scored = nearTop.map(function (c) {
            var attr = c.attributes || {};
            var bonus = 0;
            var regProv = matchProvince(attr.Region);
            if (regProv && String(regProv.code) === String(preferredProvince.code)) bonus += 10;
            var cityNorm = normalizeText(attr.City);
            var cityProv = matchProvince(attr.City);
            if (cityNorm && (cityNorm === prefCore || stripAdminPrefix(cityNorm, 'province') === prefCore)) bonus += 5;
            else if (cityProv && String(cityProv.code) !== String(preferredProvince.code)) bonus -= 8;
            return { candidate: c, total: (c.score || 0) + bonus };
        });
        scored.sort(function (a, b) { return b.total - a.total; });
        return scored[0].candidate;
    }

    async function geocodeWithArcGis(queries, preferredProvince) {
        for (var i = 0; i < queries.length; i++) {
            try {
                var url = 'https://geocode.arcgis.com/arcgis/rest/services/World/GeocodeServer/findAddressCandidates?f=json&singleLine=' + encodeURIComponent(queries[i]) + '&countryCode=VNM&outFields=Match_addr,StAddr,Nbrhd,District,City,Subregion,Region&maxLocations=5';
                var res = await fetch(url);
                var data = await res.json();
                if (data && data.candidates && data.candidates.length > 0 && data.candidates[0].score >= 70) {
                    var best = pickBestArcGisCandidate(data.candidates, preferredProvince);
                    return {
                        lat: best.location.y,
                        lon: best.location.x,
                        attributes: best.attributes || {},
                        score: best.score
                    };
                }
            } catch (e) { }
        }
        return null;
    }

    async function reverseGeocodeNominatim(lat, lon) {
        try {
            var url = 'https://nominatim.openstreetmap.org/reverse?format=json&lat=' + lat + '&lon=' + lon + '&zoom=18&addressdetails=1&accept-language=vi';
            var res = await fetch(url);
            var data = await res.json();
            return (data && data.address) ? data.address : {};
        } catch (e) {
            return {};
        }
    }

    async function applyResolvedLocationToComboboxes(parsedInput, geoResult, nominatimAddr) {
        var attr = (geoResult && geoResult.attributes) ? geoResult.attributes : {};
        var nomAddr = nominatimAddr || {};

        var province = parsedInput.detectedProvince;
        if (!province) {
            var provCandidates = [attr.Region, nomAddr.state, nomAddr.province, nomAddr.city, attr.Subregion, attr.City];
            for (var i = 0; i < provCandidates.length; i++) {
                province = matchProvince(provCandidates[i]);
                if (province) break;
            }
        }
        if (!province) return { province: null, district: null, wardName: '' };

        var tinhEl = $('mb-tinh');
        var quanEl = $('mb-quan');
        var phuongEl = $('mb-phuong');
        if (!tinhEl || !quanEl || !phuongEl) return { province: null, district: null, wardName: '' };

        tinhEl.value = String(province.code);
        var provinceData = await loadDistricts(province.code);
        var districts = (provinceData && provinceData.districts) ? provinceData.districts : [];

        var userMiddleSegments = [];
        if (parsedInput.segments.length >= 2) {
            var endIdx = parsedInput.provinceSegmentIndex > 0 ? parsedInput.provinceSegmentIndex : parsedInput.segments.length;
            for (var s = endIdx - 1; s >= 1; s--) userMiddleSegments.push(parsedInput.segments[s]);
        }

        var matchAddrSegments = (attr.Match_addr || '')
            .split(',')
            .map(function (seg) { return seg.trim(); })
            .filter(function (seg) { return seg && !/^\d{4,6}$/.test(seg); });

        var districtCandidates = userMiddleSegments.concat([
            attr.Subregion, attr.District, nomAddr.city_district, nomAddr.county, nomAddr.district, attr.City, nomAddr.town, nomAddr.city
        ]).concat(matchAddrSegments);
        if (parsedInput.provinceSegmentIndex > 0) districtCandidates.unshift(parsedInput.segments[parsedInput.provinceSegmentIndex]);
        else if (parsedInput.trailingNoCommaProvinceText) districtCandidates.unshift(parsedInput.trailingNoCommaProvinceText);

        var matchedDistrict = matchAdminList(districtCandidates, districts, 'district');
        var matchedWard = null;

        var wardCandidates = userMiddleSegments.concat([
            attr.Nbrhd, nomAddr.quarter, nomAddr.suburb, nomAddr.village, nomAddr.hamlet, attr.District, attr.City, nomAddr.neighbourhood
        ]).concat(matchAddrSegments);

        if (!matchedDistrict && districts.length > 0) {
            for (var dIdx = 0; dIdx < districts.length; dIdx++) {
                var foundW = matchAdminList(wardCandidates, districts[dIdx].wards || [], 'ward');
                if (foundW) {
                    matchedDistrict = districts[dIdx];
                    matchedWard = foundW;
                    break;
                }
            }
        }

        var provCore = stripAdminPrefix(normalizeText(province.name), 'province');
        if (!matchedDistrict && districts.length > 0) {
            matchedDistrict = districts.find(function (d) {
                return stripAdminPrefix(normalizeText(d.name), 'district') === provCore;
            }) || null;
        }

        function pickDynamicWardLabel(distCoreCheck) {
            var fb = [nomAddr.suburb, nomAddr.quarter, nomAddr.village, nomAddr.hamlet, attr.Nbrhd, attr.City].filter(Boolean);
            for (var k = 0; k < fb.length; k++) {
                var fwNorm = normalizeText(fb[k]);
                var fwCore = stripAdminPrefix(fwNorm, 'ward');
                var hasPrefix = /^(phuong|xa|thi tran)\s+/.test(fwNorm);
                if (hasPrefix || (fwCore && fwCore !== provCore && fwCore !== distCoreCheck)) return fb[k];
            }
            return '';
        }

        var selectedWardName = '';
        if (matchedDistrict) {
            quanEl.value = String(matchedDistrict.code);
            var wards = await loadWards(province.code, matchedDistrict.code);
            var distCore = stripAdminPrefix(normalizeText(matchedDistrict.name), 'district');

            if (!matchedWard) {
                var filteredWardCands = wardCandidates.filter(function (c) {
                    if (!c) return false;
                    var n = normalizeText(c);
                    var wCore = stripAdminPrefix(n, 'ward');
                    if (/^(phuong|xa|thi tran)\s+/.test(n)) return true;
                    return wCore !== provCore && wCore !== distCore;
                });
                matchedWard = matchAdminList(filteredWardCands, wards, 'ward');
            }

            if (matchedWard) {
                phuongEl.value = String(matchedWard.code);
                selectedWardName = matchedWard.name;
            } else {
                var dynamicWard = pickDynamicWardLabel(distCore);
                if (dynamicWard) {
                    var opt = document.createElement('option');
                    opt.value = 'auto_ward';
                    opt.setAttribute('data-name', dynamicWard);
                    opt.textContent = dynamicWard;
                    phuongEl.appendChild(opt);
                    phuongEl.value = 'auto_ward';
                    selectedWardName = dynamicWard;
                }
            }
        } else {
            var twoTierWard = pickDynamicWardLabel('');
            if (twoTierWard) {
                phuongEl.innerHTML = '<option value="">-- Phường/Xã --</option>';
                var opt2 = document.createElement('option');
                opt2.value = 'auto_ward';
                opt2.setAttribute('data-name', twoTierWard);
                opt2.textContent = twoTierWard;
                phuongEl.appendChild(opt2);
                phuongEl.value = 'auto_ward';
                phuongEl.disabled = false;
                selectedWardName = twoTierWard;
            }
        }

        updateSummary();
        return { province: province, district: matchedDistrict, wardName: selectedWardName };
    }

    async function autoFillComboboxesFromInput(rawVal) {
        var reqId = ++state.autoFillRequestId;
        await ensureProvincesLoaded();

        var parsed = parseAddressFromInput(rawVal);
        var tinhEl = $('mb-tinh');
        var selectedProvObj = null;
        if (!parsed.detectedProvince && tinhEl && tinhEl.value) {
            selectedProvObj = state.provinces.find(function (p) { return String(p.code) === String(tinhEl.value); }) || null;
        }
        var targetProv = parsed.detectedProvince || selectedProvObj;
        if (!targetProv && rawVal.length < 8) return;

        showAddrHint('<i class="bi bi-hourglass-split"></i> Đang tự động nhận diện khu vực từ địa chỉ...', false);

        try {
            var queries = [];
            if (parsed.detectedProvince) {
                queries.push(rawVal + ', Việt Nam');
                var streetOnly = cleanStreetFromAddress(rawVal, parsed.detectedProvince.name, '', '');
                if (streetOnly && streetOnly !== rawVal) queries.push(streetOnly + ', ' + parsed.detectedProvince.name + ', Việt Nam');
            } else if (selectedProvObj) {
                queries.push(rawVal + ', ' + selectedProvObj.name + ', Việt Nam');
            } else {
                queries.push(rawVal + ', Việt Nam');
            }

            var geo = await geocodeWithArcGis(queries, targetProv);
            if (reqId !== state.autoFillRequestId) return;

            if (!geo) {
                if (parsed.detectedProvince && tinhEl) {
                    tinhEl.value = String(parsed.detectedProvince.code);
                    await loadDistricts(parsed.detectedProvince.code);
                    updateSummary();
                    showAddrHint('<i class="bi bi-check2-circle"></i> Đã chọn: <strong>' + escHtml(parsed.detectedProvince.name) + '</strong>.', true);
                } else {
                    hideAddrHint();
                }
                return;
            }

            var nom = await reverseGeocodeNominatim(geo.lat, geo.lon);
            if (reqId !== state.autoFillRequestId) return;

            var applied = await applyResolvedLocationToComboboxes(parsed, geo, nom);
            if (reqId !== state.autoFillRequestId) return;

            var tinhEl2 = $('mb-tinh');
            var quanEl2 = $('mb-quan');
            var phuongEl2 = $('mb-phuong');
            state.lastAutoGeocode = {
                rawText: rawVal,
                lat: geo.lat,
                lon: geo.lon,
                provinceCode: tinhEl2 ? tinhEl2.value : '',
                districtCode: quanEl2 ? quanEl2.value : '',
                wardValue: phuongEl2 ? phuongEl2.value : '',
                tinhName: applied.province ? applied.province.name : '',
                quanName: applied.district ? applied.district.name : '',
                wardName: applied.wardName || ''
            };

            var areaLabel = [applied.wardName, applied.district ? applied.district.name : '', applied.province ? applied.province.name : ''].filter(Boolean).join(', ');
            if (areaLabel) {
                showAddrHint('<i class="bi bi-check2-circle"></i> Đã tự động điền khu vực: <strong>' + escHtml(areaLabel) + '</strong>. Nhấn <b>Đo khoảng cách</b> hoặc <b>Đặt lịch</b> để tính phí.', true);
            } else {
                hideAddrHint();
            }
        } catch (e) {
            hideAddrHint();
        }
    }

    function setLocationMode(mode) {
        state.locationMode = mode === 'outdoor' ? 'outdoor' : 'studio';
        var btnStudio = $('mb-mode-studio');
        var btnOutdoor = $('mb-mode-outdoor');
        var studioBox = $('mb-studio-box');
        var outdoorBox = $('mb-outdoor-box');

        if (btnStudio) {
            btnStudio.classList.toggle('active', state.locationMode === 'studio');
            btnStudio.setAttribute('aria-checked', state.locationMode === 'studio' ? 'true' : 'false');
        }
        if (btnOutdoor) {
            btnOutdoor.classList.toggle('active', state.locationMode === 'outdoor');
            btnOutdoor.setAttribute('aria-checked', state.locationMode === 'outdoor' ? 'true' : 'false');
        }
        if (studioBox) studioBox.style.display = state.locationMode === 'studio' ? 'block' : 'none';
        if (outdoorBox) outdoorBox.style.display = state.locationMode === 'outdoor' ? 'block' : 'none';

        if (state.locationMode === 'studio') {
            invalidateOutdoorDistance();
            hideAddrHint();
        } else {
            invalidateOutdoorDistance();
            ensureProvincesLoaded();
        }
        updateSummary();
    }

    function getComposedAddress() {
        if (state.locationMode === 'studio') {
            return STUDIO_ADDRESS_TEXT;
        }
        var soNha = (($('mb-sonha') && $('mb-sonha').value) || '').trim();
        var tinhEl = $('mb-tinh');
        var quanEl = $('mb-quan');
        var phuongEl = $('mb-phuong');
        var tinhName = (tinhEl && tinhEl.value && tinhEl.options[tinhEl.selectedIndex]) ? (tinhEl.options[tinhEl.selectedIndex].getAttribute('data-name') || '') : '';
        var quanName = (quanEl && quanEl.value && quanEl.options[quanEl.selectedIndex]) ? (quanEl.options[quanEl.selectedIndex].getAttribute('data-name') || '') : '';
        var phuongName = (phuongEl && phuongEl.value && phuongEl.options[phuongEl.selectedIndex]) ? (phuongEl.options[phuongEl.selectedIndex].getAttribute('data-name') || '') : '';

        var parts = [];
        if (soNha) parts.push(soNha);
        var normSoNha = normalizeText(soNha);
        if (phuongName && normSoNha.indexOf(stripAdminPrefix(normalizeText(phuongName), 'ward')) === -1) parts.push(phuongName);
        if (quanName && normSoNha.indexOf(stripAdminPrefix(normalizeText(quanName), 'district')) === -1) parts.push(quanName);
        if (tinhName && normSoNha.indexOf(stripAdminPrefix(normalizeText(tinhName), 'province')) === -1) parts.push(tinhName);
        return parts.join(', ');
    }

    function invalidateOutdoorDistance() {
        state.distanceRequestId++;
        state.distanceCalculated = false;
        state.calculatedAddress = '';
        state.distanceKm = 0;
        state.travelFee = 0;
        state.manualTravelFee = false;
        state.requiresSeparateTravelFeeAgreement = false;

        var feeInput = $('mb-travel-fee');
        if (feeInput) {
            feeInput.value = '0';
            feeInput.style.color = '';
            feeInput.style.fontWeight = '';
        }
        var distBox = $('mb-dist-result');
        if (distBox) {
            distBox.style.display = 'none';
            distBox.style.color = '';
            distBox.style.backgroundColor = '';
            distBox.style.borderColor = '';
        }
        updateSummary();
    }

    async function calculateOutdoorDistance() {
        var soNhaInput = $('mb-sonha');
        var soNha = soNhaInput ? soNhaInput.value.trim() : '';
        var distBox = $('mb-dist-result');
        var btn = $('mb-btn-calc-dist');
        var requestId = ++state.distanceRequestId;

        state.distanceCalculated = false;
        state.calculatedAddress = '';
        state.distanceKm = 0;
        state.travelFee = 0;
        state.manualTravelFee = false;
        state.requiresSeparateTravelFeeAgreement = false;
        var feeInput = $('mb-travel-fee');
        if (feeInput) {
            feeInput.value = '0';
            feeInput.style.color = '';
            feeInput.style.fontWeight = '';
        }
        if (distBox) {
            distBox.style.color = '';
            distBox.style.backgroundColor = '';
            distBox.style.borderColor = '';
        }
        updateSummary();

        if (state.autoFillTimer) {
            clearTimeout(state.autoFillTimer);
            state.autoFillTimer = null;
        }
        state.autoFillRequestId++;

        if (!soNha) {
            if (distBox) {
                distBox.style.display = 'block';
                distBox.innerHTML = '<span style="color:var(--red)">Vui lòng nhập địa chỉ trước khi đo khoảng cách.</span>';
            }
            return false;
        }

        if (btn) { btn.disabled = true; btn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang đo...'; }
        if (distBox) {
            distBox.style.display = 'block';
            distBox.innerHTML = 'Đang định vị khu vực và đo khoảng cách...';
        }

        try {
            await ensureProvincesLoaded();

            var tinh = $('mb-tinh');
            var quan = $('mb-quan');
            var phuong = $('mb-phuong');
            var parsed = parseAddressFromInput(soNha);
            var dest = null;

            if (state.lastAutoGeocode &&
                state.lastAutoGeocode.rawText === soNha &&
                tinh && tinh.value === state.lastAutoGeocode.provinceCode &&
                quan && quan.value === state.lastAutoGeocode.districtCode &&
                phuong && phuong.value === state.lastAutoGeocode.wardValue) {
                dest = { lat: state.lastAutoGeocode.lat, lon: state.lastAutoGeocode.lon };
                var cleaned = cleanStreetFromAddress(soNha, state.lastAutoGeocode.tinhName, state.lastAutoGeocode.quanName, state.lastAutoGeocode.wardName);
                if (cleaned && soNhaInput) soNhaInput.value = cleaned;
                hideAddrHint();
            } else {
                var hasDiffProv = parsed.detectedProvince && tinh && String(parsed.detectedProvince.code) !== String(tinh.value);
                var hasMissing = !tinh || !tinh.value || !quan || !quan.value || !phuong || !phuong.value;
                var shouldAutoFill = hasDiffProv || hasMissing || (parsed.detectedProvince && !state.userTouchedDistrictOrWard);

                var queries = [];
                var preferredProv = parsed.detectedProvince;
                if (shouldAutoFill) {
                    if (parsed.detectedProvince) {
                        var streetOnly = cleanStreetFromAddress(soNha, parsed.detectedProvince.name, '', '');
                        if (streetOnly && streetOnly !== soNha) queries.push(streetOnly + ', ' + parsed.detectedProvince.name + ', Việt Nam');
                        queries.push(soNha + ', Việt Nam');
                    } else if (tinh && tinh.value) {
                        var selTinhName = tinh.options[tinh.selectedIndex].getAttribute('data-name') || '';
                        var selQuanName = (quan && quan.value) ? (quan.options[quan.selectedIndex].getAttribute('data-name') || '') : '';
                        preferredProv = state.provinces.find(function (p) { return String(p.code) === String(tinh.value); }) || null;
                        if (selQuanName) queries.push(soNha + ', ' + selQuanName + ', ' + selTinhName + ', Việt Nam');
                        queries.push(soNha + ', ' + selTinhName + ', Việt Nam');
                    } else {
                        queries.push(soNha + ', Việt Nam');
                    }

                    dest = await geocodeWithArcGis(queries, preferredProv);
                    if (!dest) throw new Error('Không tìm thấy tọa độ cho địa chỉ này. Thử nhập kèm tên Tỉnh/Thành phố.');

                    var nom = await reverseGeocodeNominatim(dest.lat, dest.lon);
                    var applied = await applyResolvedLocationToComboboxes(parsed, dest, nom);
                    var finalTinh = (tinh && tinh.value) ? (tinh.options[tinh.selectedIndex].getAttribute('data-name') || '') : (applied.province ? applied.province.name : '');
                    var finalQuan = (quan && quan.value) ? (quan.options[quan.selectedIndex].getAttribute('data-name') || '') : (applied.district ? applied.district.name : '');
                    var finalPhuong = (phuong && phuong.value) ? (phuong.options[phuong.selectedIndex].getAttribute('data-name') || '') : (applied.wardName || '');
                    var cleanedStreet = cleanStreetFromAddress(soNha, finalTinh, finalQuan, finalPhuong);
                    if (cleanedStreet && soNhaInput) soNhaInput.value = cleanedStreet;
                    hideAddrHint();
                } else {
                    var tName = tinh.options[tinh.selectedIndex].getAttribute('data-name') || '';
                    var qName = quan.options[quan.selectedIndex].getAttribute('data-name') || '';
                    var wName = phuong.options[phuong.selectedIndex].getAttribute('data-name') || '';
                    var cleanedIn = cleanStreetFromAddress(soNha, tName, qName, wName);
                    if (cleanedIn && cleanedIn !== soNha && soNhaInput) {
                        soNhaInput.value = cleanedIn;
                        soNha = cleanedIn;
                    }
                    preferredProv = state.provinces.find(function (p) { return String(p.code) === String(tinh.value); }) || null;
                    queries.push(soNha + ', ' + wName + ', ' + qName + ', ' + tName + ', Việt Nam');
                    queries.push(soNha + ', ' + qName + ', ' + tName + ', Việt Nam');
                    queries.push(wName + ', ' + qName + ', ' + tName + ', Việt Nam');
                    dest = await geocodeWithArcGis(queries, preferredProv);
                    if (!dest) throw new Error('Không tìm thấy tọa độ cho địa chỉ này.');
                    hideAddrHint();
                }
            }

            var distQs = new URLSearchParams();
            if (dest && typeof dest.lat === 'number' && typeof dest.lon === 'number') {
                distQs.set('lat', String(dest.lat));
                distQs.set('lon', String(dest.lon));
            }
            var composedAddr = getComposedAddress();
            if (composedAddr) distQs.set('address', composedAddr);
            var rRes = await fetch('/Booking/CalculateTravelDistance?' + distQs.toString());
            var rData = await rRes.json();
            if (!rData || !rData.success) throw new Error((rData && rData.message) || 'Không đo được tuyến đường.');
            if (requestId !== state.distanceRequestId) return false;

            var km = rData.distanceKm;
            var sourceTag = rData.usedGeminiAi ? ' (AI + Đường bộ)' : '';
            var durTag = rData.durationText ? (' ~' + rData.durationText) : '';
            state.distanceKm = km;
            var fee = 0;
            var isOverMax = km > 200;
            if (!isOverMax) {
                if (km <= 10) fee = 0;
                else if (km <= 30) fee = Math.min(120000, (km - 10) * 6000);
                else if (km <= 60) fee = 500000;
                else if (km <= 120) fee = 900000;
                else fee = 1600000;
            }
            state.travelFee = fee;
            state.distanceCalculated = true;
            state.calculatedAddress = composedAddr;
            var feeInput = $('mb-travel-fee');
            if (feeInput) {
                feeInput.value = String(fee);
                feeInput.style.color = fee > TRAVEL_FEE_CONFIRMATION_THRESHOLD ? 'var(--red)' : '';
                feeInput.style.fontWeight = fee > TRAVEL_FEE_CONFIRMATION_THRESHOLD ? '700' : '';
            }

            if (distBox) {
                if (isOverMax) {
                    distBox.innerHTML = '<span style="color:var(--red);font-weight:700"><i class="bi bi-lock-fill"></i> Khoảng cách' + sourceTag + ': ' + km + ' km' + durTag + ' (vượt 200 km) — Khóa tự động tính phí. Admin vui lòng chốt & nhập phí phụ thu thỏa thuận bên dưới (hoặc để 0 nếu chưa chốt).</span>';
                } else if (fee === 0) {
                    distBox.innerHTML = '<span style="color:var(--green);font-weight:700"><i class="bi bi-check-circle-fill"></i> Khoảng cách' + sourceTag + ': ' + km + ' km' + durTag + ' — Miễn phí di chuyển</span>';
                } else if (fee > TRAVEL_FEE_CONFIRMATION_THRESHOLD) {
                    distBox.style.color = 'var(--red)';
                    distBox.style.backgroundColor = '#fff5f5';
                    distBox.style.borderColor = 'var(--red)';
                    distBox.innerHTML = '<span style="color:var(--red);font-weight:700"><i class="bi bi-exclamation-triangle-fill"></i> Khoảng cách' + sourceTag + ': ' + km + ' km' + durTag + ' — Phí di chuyển: ' + fmtMoney(fee) + '</span>';
                } else {
                    distBox.style.color = '';
                    distBox.style.backgroundColor = '';
                    distBox.style.borderColor = '';
                    distBox.innerHTML = '<span style="color:#9a6b16;font-weight:700"><i class="bi bi-geo-alt-fill"></i> Khoảng cách' + sourceTag + ': ' + km + ' km' + durTag + ' — Phí di chuyển: ' + fmtMoney(fee) + '</span>';
                }
            }
            updateSummary();
            return true;
        } catch (err) {
            if (requestId === state.distanceRequestId && distBox) {
                distBox.innerHTML = '<span style="color:var(--red)"><i class="bi bi-exclamation-triangle-fill"></i> ' + escHtml((err && err.message) || 'Không thể đo tự động') + ' — Có thể tự nhập phí di chuyển bên dưới.</span>';
            }
            return false;
        } finally {
            if (btn) { btn.disabled = false; btn.innerHTML = '<i class="bi bi-geo-alt"></i> Đo khoảng cách'; }
        }
    }

    // ─── DATE & SLOTS ───────────────────────────────────────────────
    function renderSlots(bookedMap, maxSlots) {
        var wrap = $('mb-slot-grid');
        var notice = $('mb-slot-notice');
        if (!wrap) return;

        var html = '';
        var availCount = 0;
        SLOTS.forEach(function (t) {
            var used = (bookedMap && bookedMap[t]) ? bookedMap[t] : 0;
            var isFull = maxSlots > 0 && used >= maxSlots;
            if (!isFull) availCount++;
            if (isFull && state.selectedSlot === t) state.selectedSlot = '';

            var activeCls = state.selectedSlot === t ? ' active' : '';
            var sub = maxSlots > 0
                ? (isFull ? 'Hết chỗ' : ('Còn ' + (maxSlots - used) + '/' + maxSlots))
                : 'Chọn giờ';

            html += '<button type="button" class="mb-slot-btn' + activeCls + '" data-slot="' + t + '"' + (isFull ? ' disabled' : '') + '>';
            html += t + '<small>' + sub + '</small></button>';
        });
        wrap.innerHTML = html;

        wrap.querySelectorAll('.mb-slot-btn').forEach(function (btn) {
            btn.addEventListener('click', function () {
                if (this.disabled) return;
                state.selectedSlot = this.getAttribute('data-slot');
                wrap.querySelectorAll('.mb-slot-btn').forEach(function (b) { b.classList.remove('active'); });
                this.classList.add('active');
                updateSummary();
            });
        });

        if (notice) {
            if (!state.selectedService || !state.selectedDate) {
                notice.className = 'mb-hint';
                notice.textContent = 'Chọn gói chụp và ngày để xem khung giờ trống.';
            } else if (availCount === 0) {
                notice.className = 'mb-hint err';
                notice.textContent = 'Ngày ' + formatDateVi(state.selectedDate) + ' đã kín lịch.';
            } else {
                notice.className = 'mb-hint ok';
                notice.textContent = 'Còn ' + availCount + '/5 khung giờ trống (' + maxSlots + ' ekip/slot).';
            }
        }
    }

    function refreshSlots() {
        if (!state.selectedService || !state.selectedDate) {
            renderSlots({}, 0);
            return;
        }
        var url = '/Admin/GetBookedSlots?date=' + encodeURIComponent(state.selectedDate) + '&serviceId=' + encodeURIComponent(state.selectedService.MaDichVu);
        fetch(url)
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (!res || !res.success) {
                    renderSlots({}, 0);
                    return;
                }
                var map = {};
                (res.bookedSlots || []).forEach(function (item) {
                    map[item.KhungGio] = item.Count;
                });
                renderSlots(map, res.maxSlots || 1);
                updateSummary();
            })
            .catch(function () { renderSlots({}, 0); });
    }

    // ─── PAYMENT & SUMMARY ──────────────────────────────────────────
    function setPayMode(mode) {
        state.payMode = mode;
        document.querySelectorAll('.mb-pay-opt').forEach(function (btn) {
            btn.classList.toggle('active', btn.getAttribute('data-pay-mode') === mode);
        });
        updateSummary();
    }

    function computeTotals() {
        var base = state.selectedService ? (Number(state.selectedService.GiaTien) || 0) : 0;
        var extra = 0;
        if (state.selectedService && state.selectedService.DichVuBoSungs) {
            state.selectedService.DichVuBoSungs.forEach(function (a) {
                if (state.selectedAddonIds.indexOf(a.MaDVBS) > -1) {
                    extra += Number(a.GiaTien) || 0;
                }
            });
        }
        var travel = state.locationMode === 'studio' ? 0 : Math.max(0, Number(state.travelFee) || 0);
        var total = base + extra + travel;
        var paid = 0;
        if (state.payMode === 'DatCoc') paid = Math.round(total * 0.3);
        else if (state.payMode === 'ThanhToanHet') paid = total;
        else paid = 0;
        var remaining = Math.max(0, total - paid);
        return { base: base, extra: extra, travel: travel, total: total, paid: paid, remaining: remaining };
    }

    function updateSummary() {
        var t = computeTotals();
        var custName = (($('mb-cust-name') && $('mb-cust-name').value) || '').trim();
        var custPhone = (($('mb-cust-phone') && $('mb-cust-phone').value) || '').trim();
        var addr = getComposedAddress();

        if ($('mb-sum-customer')) $('mb-sum-customer').textContent = custName || '—';
        if ($('mb-sum-phone')) $('mb-sum-phone').textContent = custPhone || '—';
        if ($('mb-sum-service')) $('mb-sum-service').textContent = state.selectedService ? state.selectedService.TenDichVu : '—';
        if ($('mb-sum-date')) $('mb-sum-date').textContent = formatDateVi(state.selectedDate);
        if ($('mb-sum-slot')) $('mb-sum-slot').textContent = state.selectedSlot || '—';
        if ($('mb-sum-loc')) $('mb-sum-loc').textContent = addr || 'Chưa nhập địa chỉ';

        if ($('mb-sum-base')) $('mb-sum-base').textContent = fmtMoney(t.base);
        if ($('mb-sum-extra')) $('mb-sum-extra').textContent = fmtMoney(t.extra);
        var distanceLabel = state.locationMode === 'studio'
            ? '0 km'
            : (state.distanceCalculated ? state.distanceKm + ' km' : 'Chưa đo');
        if ($('mb-sum-dist-lbl')) $('mb-sum-dist-lbl').textContent = distanceLabel;
        if ($('mb-sum-travel')) {
            var hasTravelFeeResult = state.locationMode === 'studio' || state.distanceCalculated || state.manualTravelFee;
            var pendingSeparateFee = state.requiresSeparateTravelFeeAgreement && t.travel <= 0;
            $('mb-sum-travel').textContent = t.travel > 0
                ? fmtMoney(t.travel)
                : (pendingSeparateFee ? 'Thỏa thuận riêng (chưa nhập phí)' : (hasTravelFeeResult ? 'Miễn phí' : 'Chưa tính'));
            $('mb-sum-travel').style.color = pendingSeparateFee || t.travel > TRAVEL_FEE_CONFIRMATION_THRESHOLD
                ? 'var(--red)'
                : (t.travel > 0 ? '#9a6b16' : 'var(--green)');
            $('mb-sum-travel').style.fontWeight = pendingSeparateFee || t.travel > TRAVEL_FEE_CONFIRMATION_THRESHOLD ? '700' : '';
        }
        if ($('mb-sum-total')) $('mb-sum-total').textContent = fmtMoney(t.total);
        if ($('mb-sum-paid')) $('mb-sum-paid').textContent = fmtMoney(t.paid);
        if ($('mb-sum-remaining')) $('mb-sum-remaining').textContent = fmtMoney(t.remaining);

        if ($('mb-pay-val-coc')) $('mb-pay-val-coc').textContent = fmtMoney(Math.round(t.total * 0.3));
        if ($('mb-pay-val-full')) $('mb-pay-val-full').textContent = fmtMoney(t.total);
    }

    // ─── SUBMIT & RESET ─────────────────────────────────────────────
    function resetForm() {
        hideAlert();
        if ($('mb-cust-name')) $('mb-cust-name').value = '';
        if ($('mb-cust-phone')) $('mb-cust-phone').value = '';
        if ($('mb-cust-email')) $('mb-cust-email').value = '';
        if ($('mb-phone-hint')) { $('mb-phone-hint').textContent = ''; $('mb-phone-hint').className = 'mb-hint'; }
        if ($('mb-pkg-search')) $('mb-pkg-search').value = '';
        if ($('mb-sonha')) $('mb-sonha').value = '';
        if ($('mb-tinh')) $('mb-tinh').value = '';
        if ($('mb-quan')) { $('mb-quan').innerHTML = '<option value="">-- Quận/Huyện --</option>'; $('mb-quan').disabled = true; }
        if ($('mb-phuong')) { $('mb-phuong').innerHTML = '<option value="">-- Phường/Xã --</option>'; $('mb-phuong').disabled = true; }
        if ($('mb-dist-result')) $('mb-dist-result').style.display = 'none';
        hideAddrHint();
        state.lastAutoGeocode = null;
        state.userTouchedDistrictOrWard = false;
        if ($('mb-travel-fee')) $('mb-travel-fee').value = '0';
        if ($('mb-note')) $('mb-note').value = '';
        if ($('mb-pay-method')) $('mb-pay-method').value = 'Tiền mặt tại studio';
        if ($('mb-status')) $('mb-status').value = 'Đã xác nhận';
        if ($('mb-send-email')) $('mb-send-email').checked = false;

        state.selectedService = null;
        state.selectedAddonIds = [];
        state.distanceKm = 0;
        state.distanceCalculated = false;
        state.calculatedAddress = '';
        state.distanceRequestId++;
        state.travelFee = 0;
        state.manualTravelFee = false;
        state.requiresSeparateTravelFeeAgreement = false;
        state.selectedDate = getTodayIso();
        state.selectedSlot = '';
        if ($('mb-date')) $('mb-date').value = state.selectedDate;

        setLocationMode('studio');
        setPayMode('DatCoc');
        renderPackages();
        renderAddons();
        renderSlots({}, 0);
        updateSummary();
    }

    function submitManualBooking(e) {
        if (e) e.preventDefault();
        hideAlert();

        var name = (($('mb-cust-name') && $('mb-cust-name').value) || '').trim();
        var phoneRaw = (($('mb-cust-phone') && $('mb-cust-phone').value) || '').trim();
        var email = (($('mb-cust-email') && $('mb-cust-email').value) || '').trim();
        var addr = getComposedAddress();
        var note = (($('mb-note') && $('mb-note').value) || '').trim();
        var payMethod = ($('mb-pay-method') && $('mb-pay-method').value) || 'Tiền mặt tại studio';
        var status = ($('mb-status') && $('mb-status').value) || 'Đã xác nhận';
        var sendEmail = !!($('mb-send-email') && $('mb-send-email').checked);

        if (name.length < 2) {
            showAlert('error', 'Vui lòng nhập <b>Họ và tên</b> (tối thiểu 2 ký tự).');
            if ($('mb-cust-name')) $('mb-cust-name').focus();
            return;
        }
        var phoneCheck = validateVnPhone(phoneRaw);
        if (!phoneCheck.valid) {
            showAlert('error', escHtml(phoneCheck.message));
            if ($('mb-cust-phone')) $('mb-cust-phone').focus();
            return;
        }
        if (!state.selectedService) {
            showAlert('error', 'Vui lòng chọn <b>Gói chụp</b>.');
            return;
        }
        if (!addr) {
            showAlert('error', 'Vui lòng chọn <b>Tại studio</b> hoặc nhập <b>Địa chỉ</b>.');
            return;
        }
        if (!state.selectedDate) {
            showAlert('error', 'Vui lòng chọn <b>Ngày chụp</b>.');
            return;
        }
        if (!state.selectedSlot) {
            showAlert('error', 'Vui lòng chọn <b>Khung giờ</b>.');
            return;
        }

        if (state.locationMode === 'outdoor' && !state.manualTravelFee &&
            (!state.distanceCalculated || state.calculatedAddress !== addr)) {
            var measureSubmitBtn = $('mb-btn-submit');
            if (measureSubmitBtn) {
                measureSubmitBtn.disabled = true;
                measureSubmitBtn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang đo khoảng cách...';
            }
            calculateOutdoorDistance().then(function (measured) {
                if (measureSubmitBtn) {
                    measureSubmitBtn.disabled = false;
                    measureSubmitBtn.innerHTML = '<i class="bi bi-calendar-plus"></i> Đặt lịch';
                }
                if (measured) {
                    showAlert('success', state.requiresSeparateTravelFeeAgreement
                        ? 'Đã đo quãng đường. Phí không được tính tự động; nếu đã chốt phí với khách, nhập mức phí bên dưới rồi nhấn <b>Đặt lịch</b>.'
                        : 'Đã tính phí di chuyển. Vui lòng kiểm tra tổng tiền rồi nhấn <b>Đặt lịch</b> lần nữa để lưu.');
                } else {
                    showAlert('error', 'Chưa đo được quãng đường. Vui lòng kiểm tra địa chỉ hoặc nhập phí di chuyển thủ công.');
                }
            });
            return;
        }

        var totals = computeTotals();
        var submitBtn = $('mb-btn-submit');
        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang đặt lịch...';
        }

        var fd = new FormData();
        fd.append('TenKhachHang', name);
        fd.append('SoDienThoai', phoneCheck.normalized);
        fd.append('Email', email);
        fd.append('MaDichVu', String(state.selectedService.MaDichVu));
        fd.append('NgayChup', state.selectedDate);
        fd.append('KhungGio', state.selectedSlot);
        fd.append('DiaDiem', addr);
        fd.append('ChupTaiStudio', state.locationMode === 'studio' ? 'true' : 'false');
        fd.append('QuangDuongKm', state.locationMode === 'studio' || state.distanceCalculated
            ? String(state.locationMode === 'studio' ? 0 : state.distanceKm)
            : '');
        fd.append('GhiChu', note);
        fd.append('AddonIds', state.selectedAddonIds.join(','));
        fd.append('PhiDiChuyen', String(totals.travel));
        fd.append('DaXacNhanPhiDiChuyen', 'false');
        fd.append('PhiDiChuyenDaXacNhan', '0');
        fd.append('HinhThucThanhToan', state.payMode);
        fd.append('PhuongThucThanhToan', payMethod);
        fd.append('TrangThai', status);
        fd.append('GuiEmailXacNhan', sendEmail ? 'true' : 'false');

        fetch('/Admin/CreateManualBooking', { method: 'POST', body: fd })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    var targetSec = res.trangThai === 'Chờ xác nhận' ? 'booking-pending' : 'booking-confirmed';
                    var extraMail = res.emailSent ? ' (đã gửi email xác nhận cho khách)' : '';
                    showAlert(
                        'success',
                        '<strong><i class="bi bi-check-circle-fill"></i> ' + escHtml(res.message) + extraMail + '</strong>'
                        + '<div style="margin-top:8px;display:flex;gap:8px;flex-wrap:wrap">'
                        + '<button type="button" class="btn btn-primary btn-sm" onclick="switchSection(\'' + targetSec + '\')"><i class="bi bi-list-check"></i> Xem danh sách</button>'
                        + '<button type="button" class="btn btn-sm" onclick="window.HamaManualBooking.reset()"><i class="bi bi-plus-circle"></i> Đặt lịch khác</button>'
                        + '</div>'
                    );
                    refreshSlots();
                    if (typeof loadThongKe === 'function') loadThongKe();
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Không thể đặt lịch. Vui lòng thử lại.'));
                }
            })
            .catch(function () {
                showAlert('error', 'Lỗi kết nối máy chủ khi đặt lịch.');
            })
            .finally(function () {
                if (submitBtn) {
                    submitBtn.disabled = false;
                    submitBtn.innerHTML = '<i class="bi bi-calendar-plus"></i> Đặt lịch';
                }
            });
    }

    // ─── INIT ───────────────────────────────────────────────────────
    function init() {
        if (!state.initialized) {
            state.initialized = true;
            state.selectedDate = getTodayIso();
            if ($('mb-date')) {
                $('mb-date').value = state.selectedDate;
                $('mb-date').min = state.selectedDate;
                $('mb-date').addEventListener('change', function () {
                    state.selectedDate = this.value;
                    state.selectedSlot = '';
                    updateSummary();
                    refreshSlots();
                });
            }

            if ($('mb-cust-name')) $('mb-cust-name').addEventListener('input', updateSummary);
            if ($('mb-cust-phone')) {
                $('mb-cust-phone').addEventListener('input', function () {
                    updateSummary();
                    var hint = $('mb-phone-hint');
                    if (!hint) return;
                    if (!this.value.trim()) { hint.textContent = ''; hint.className = 'mb-hint'; return; }
                    var chk = validateVnPhone(this.value);
                    hint.textContent = chk.valid ? ('SĐT hợp lệ: ' + chk.normalized) : chk.message;
                    hint.className = chk.valid ? 'mb-hint ok' : 'mb-hint err';
                });
            }
            if ($('mb-cust-email')) {
                $('mb-cust-email').addEventListener('input', function () {
                    var cb = $('mb-send-email');
                    if (cb && this.value.trim().indexOf('@') > 0) cb.disabled = false;
                });
            }
            if ($('mb-pkg-search')) $('mb-pkg-search').addEventListener('input', renderPackages);

            if ($('mb-mode-studio')) $('mb-mode-studio').addEventListener('click', function () { setLocationMode('studio'); });
            if ($('mb-mode-outdoor')) $('mb-mode-outdoor').addEventListener('click', function () { setLocationMode('outdoor'); });

            if ($('mb-tinh')) {
                $('mb-tinh').addEventListener('change', function () {
                    invalidateOutdoorDistance();
                    state.lastAutoGeocode = null;
                    state.userTouchedDistrictOrWard = false;
                    hideAddrHint();
                    loadDistricts(this.value).then(updateSummary);
                });
            }
            if ($('mb-quan')) {
                $('mb-quan').addEventListener('change', function () {
                    invalidateOutdoorDistance();
                    state.lastAutoGeocode = null;
                    state.userTouchedDistrictOrWard = true;
                    hideAddrHint();
                    var pCode = $('mb-tinh') ? $('mb-tinh').value : '';
                    loadWards(pCode, this.value).then(updateSummary);
                });
            }
            if ($('mb-phuong')) {
                $('mb-phuong').addEventListener('change', function () {
                    invalidateOutdoorDistance();
                    state.lastAutoGeocode = null;
                    state.userTouchedDistrictOrWard = true;
                    hideAddrHint();
                    updateSummary();
                });
            }

            if ($('mb-sonha')) {
                $('mb-sonha').addEventListener('keydown', function (e) {
                    if (e.key === 'Enter') {
                        e.preventDefault();
                        calculateOutdoorDistance();
                    }
                });
                $('mb-sonha').addEventListener('input', function () {
                    invalidateOutdoorDistance();
                    state.lastAutoGeocode = null;
                    state.userTouchedDistrictOrWard = false;
                    updateSummary();
                    var raw = this.value.trim();
                    if (state.autoFillTimer) clearTimeout(state.autoFillTimer);
                    if (!raw) {
                        hideAddrHint();
                        return;
                    }
                    state.autoFillTimer = setTimeout(function () {
                        ensureProvincesLoaded().then(function () {
                            var parsed = parseAddressFromInput(raw);
                            var hasTinh = !!($('mb-tinh') && $('mb-tinh').value);
                            if (parsed.detectedProvince || hasTinh || raw.length >= 10) {
                                autoFillComboboxesFromInput(raw);
                            } else {
                                hideAddrHint();
                            }
                        });
                    }, 700);
                });
            }
            ensureProvincesLoaded();
            if ($('mb-btn-calc-dist')) $('mb-btn-calc-dist').addEventListener('click', calculateOutdoorDistance);
            if ($('mb-travel-fee')) {
                $('mb-travel-fee').addEventListener('input', function () {
                    state.travelFee = Math.max(0, parseInt(this.value, 10) || 0);
                    state.manualTravelFee = true;
                    this.style.color = state.travelFee > TRAVEL_FEE_CONFIRMATION_THRESHOLD ? 'var(--red)' : '';
                    this.style.fontWeight = state.travelFee > TRAVEL_FEE_CONFIRMATION_THRESHOLD ? '700' : '';
                    updateSummary();
                });
            }

            document.querySelectorAll('.mb-pay-opt').forEach(function (btn) {
                btn.addEventListener('click', function () {
                    setPayMode(this.getAttribute('data-pay-mode'));
                });
            });

            var form = $('mb-form');
            if (form) form.addEventListener('submit', submitManualBooking);

            setLocationMode('studio');
            setPayMode('DatCoc');
            renderSlots({}, 0);
            updateSummary();
        }
        loadCatalog(true);
    }

    window.HamaManualBooking = {
        init: init,
        reset: resetForm
    };
})();
