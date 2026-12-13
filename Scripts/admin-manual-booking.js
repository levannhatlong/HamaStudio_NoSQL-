(function () {
    'use strict';

    var STUDIO_ADDRESS_TEXT = 'Hama Studio - 123 Võ Nguyên Giáp, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng';
    var STUDIO_COORDS = { lat: 16.09498, lon: 108.24488 };
    var SLOTS = ['08:00', '10:00', '14:00', '16:00', '19:00'];

    var PROVINCE_ALIASES = {
        'hcm': 'ho chi minh', 'tphcm': 'ho chi minh', 'tp hcm': 'ho chi minh', 'sai gon': 'ho chi minh', 'saigon': 'ho chi minh', 'sg': 'ho chi minh',
        'hn': 'ha noi', 'hanoi': 'ha noi',
        'dn': 'da nang', 'danang': 'da nang',
        'thua thien hue': 'hue', 'tt hue': 'hue', 'hue': 'hue',
        'hp': 'hai phong', 'haiphong': 'hai phong',
        'ct': 'can tho', 'cantho': 'can tho',
        'vung tau': 'ba ria vung tau', 'da lat': 'lam dong', 'dalat': 'lam dong',
        'nha trang': 'khanh hoa', 'hoi an': 'quang nam', 'quy nhon': 'binh dinh'
    };

    var state = {
        initialized: false,
        catalogLoaded: false,
        services: [],
        selectedService: null,
        selectedAddonIds: [],
        locationMode: 'studio', // 'studio' | 'outdoor'
        distanceKm: 0,
        travelFee: 0,
        selectedDate: '',
        selectedSlot: '',
        payMode: 'DatCoc', // 'DatCoc' | 'ThanhToanHet' | 'ChuaThanhToan'
        provinces: [],
        provinceCache: {},
        provincesPromise: null,
        autoFillTimer: null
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
        if (listEl) listEl.innerHTML = '<div class="mb-hint">Đang tải danh sách gói chụp...</div>';

        return fetch('/Admin/GetBookingFormCatalog')
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (!res || !res.success) return;
                state.services = res.services || [];
                state.catalogLoaded = true;
                renderPackages();
            })
            .catch(function () {
                if (listEl) listEl.innerHTML = '<div class="mb-hint err">Không thể tải danh sách gói chụp.</div>';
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
            listEl.innerHTML = '<div class="mb-hint">Không tìm thấy gói chụp phù hợp.</div>';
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
            wrap.innerHTML = '<div class="mb-hint">Vui lòng chọn gói chụp ở mục 2 để hiển thị các dịch vụ đi kèm.</div>';
            return;
        }
        var addons = state.selectedService.DichVuBoSungs || [];
        if (!addons.length) {
            wrap.innerHTML = '<div class="mb-hint">Gói chụp này hiện chưa có dịch vụ bổ sung riêng.</div>';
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
        var wards = (dist && dist.wards) ? dist.wards : [];
        var html = '<option value="">-- Phường/Xã --</option>';
        wards.forEach(function (w) {
            html += '<option value="' + w.code + '" data-name="' + escHtml(w.name) + '">' + escHtml(w.name) + '</option>';
        });
        phuongEl.innerHTML = html;
        phuongEl.disabled = false;
        return Promise.resolve(wards);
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

    function detectProvinceInAddress(raw) {
        var segments = (raw || '').split(',').map(function (s) { return s.trim(); }).filter(Boolean);
        for (var i = segments.length - 1; i >= 1; i--) {
            var m = matchProvince(segments[i]);
            if (m) return m;
        }
        return null;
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
            state.distanceKm = 0;
            state.travelFee = 0;
            var feeInput = $('mb-travel-fee');
            if (feeInput) feeInput.value = '0';
        } else {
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

    function calculateOutdoorDistance() {
        var addr = getComposedAddress();
        var distBox = $('mb-dist-result');
        var btn = $('mb-btn-calc-dist');
        if (!addr) {
            if (distBox) {
                distBox.style.display = 'block';
                distBox.innerHTML = '<span style="color:var(--red)">Vui lòng nhập địa chỉ chi tiết trước khi đo khoảng cách.</span>';
            }
            return;
        }

        if (btn) { btn.disabled = true; btn.innerHTML = '<i class="bi bi-hourglass-split"></i>'; }
        if (distBox) {
            distBox.style.display = 'block';
            distBox.innerHTML = 'Đang định vị và đo khoảng cách từ Hama Studio Đà Nẵng...';
        }

        var geoUrl = 'https://geocode.arcgis.com/arcgis/rest/services/World/GeocodeServer/findAddressCandidates?f=json&singleLine=' + encodeURIComponent(addr + ', Việt Nam') + '&countryCode=VNM&maxLocations=3';
        fetch(geoUrl)
            .then(function (r) { return r.json(); })
            .then(function (gData) {
                var cand = gData && gData.candidates && gData.candidates[0];
                if (!cand || !cand.location) throw new Error('Không tìm thấy tọa độ cho địa chỉ này.');
                var lon = cand.location.x;
                var lat = cand.location.y;
                var osrmUrl = 'https://router.project-osrm.org/route/v1/driving/' + STUDIO_COORDS.lon + ',' + STUDIO_COORDS.lat + ';' + lon + ',' + lat + '?overview=false';
                return fetch(osrmUrl).then(function (r) { return r.json(); });
            })
            .then(function (rData) {
                if (!rData || !rData.routes || !rData.routes.length) throw new Error('Không đo được tuyến đường.');
                var km = Math.round(rData.routes[0].distance / 1000);
                state.distanceKm = km;
                var fee = km <= 10 ? 0 : (km - 10) * 10000;
                state.travelFee = fee;
                var feeInput = $('mb-travel-fee');
                if (feeInput) feeInput.value = String(fee);

                if (distBox) {
                    if (fee === 0) {
                        distBox.innerHTML = '<span style="color:var(--green);font-weight:700"><i class="bi bi-check-circle-fill"></i> Khoảng cách: ' + km + ' km — Miễn phí di chuyển</span>';
                    } else {
                        distBox.innerHTML = '<span style="color:#9a6b16;font-weight:700"><i class="bi bi-geo-alt-fill"></i> Khoảng cách: ' + km + ' km — Phí di chuyển: ' + fmtMoney(fee) + '</span>';
                    }
                }
                updateSummary();
            })
            .catch(function (err) {
                if (distBox) {
                    distBox.innerHTML = '<span style="color:var(--red)"><i class="bi bi-exclamation-triangle-fill"></i> ' + escHtml(err.message || 'Không thể đo tự động') + ' — Bạn vẫn có thể tự nhập phí di chuyển bên dưới.</span>';
                }
            })
            .finally(function () {
                if (btn) { btn.disabled = false; btn.innerHTML = '<i class="bi bi-geo-alt"></i> Đo khoảng cách'; }
            });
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
                notice.textContent = 'Chọn gói chụp và ngày chụp để kiểm tra số ekip trống theo thời gian thực.';
            } else if (availCount === 0) {
                notice.className = 'mb-hint err';
                notice.textContent = 'Ngày ' + formatDateVi(state.selectedDate) + ' đã kín toàn bộ khung giờ cho gói này.';
            } else {
                notice.className = 'mb-hint ok';
                notice.textContent = 'Ngày ' + formatDateVi(state.selectedDate) + ' còn ' + availCount + '/5 khung giờ trống (tối đa ' + maxSlots + ' ekip/khung giờ).';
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
        if ($('mb-sum-dist-lbl')) $('mb-sum-dist-lbl').textContent = (state.locationMode === 'studio' ? '0' : state.distanceKm) + ' km';
        if ($('mb-sum-travel')) {
            $('mb-sum-travel').textContent = t.travel > 0 ? fmtMoney(t.travel) : 'Miễn phí';
            $('mb-sum-travel').style.color = t.travel > 0 ? '#9a6b16' : 'var(--green)';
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
        if ($('mb-travel-fee')) $('mb-travel-fee').value = '0';
        if ($('mb-note')) $('mb-note').value = '';
        if ($('mb-pay-method')) $('mb-pay-method').value = 'Tiền mặt tại studio';
        if ($('mb-status')) $('mb-status').value = 'Đã xác nhận';
        if ($('mb-send-email')) $('mb-send-email').checked = false;

        state.selectedService = null;
        state.selectedAddonIds = [];
        state.distanceKm = 0;
        state.travelFee = 0;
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
            showAlert('error', 'Vui lòng nhập <b>Họ và tên khách hàng</b> (tối thiểu 2 ký tự).');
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
            showAlert('error', 'Vui lòng chọn <b>Gói chụp</b> cho khách hàng.');
            return;
        }
        if (!addr) {
            showAlert('error', 'Vui lòng chọn <b>Chụp tại studio</b> hoặc nhập đầy đủ <b>Địa điểm chụp</b>.');
            return;
        }
        if (!state.selectedDate) {
            showAlert('error', 'Vui lòng chọn <b>Ngày chụp</b>.');
            return;
        }
        if (!state.selectedSlot) {
            showAlert('error', 'Vui lòng chọn <b>Khung giờ chụp</b> còn trống.');
            return;
        }

        var submitBtn = $('mb-btn-submit');
        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang tạo lịch...';
        }

        var totals = computeTotals();
        var fd = new FormData();
        fd.append('TenKhachHang', name);
        fd.append('SoDienThoai', phoneCheck.normalized);
        fd.append('Email', email);
        fd.append('MaDichVu', String(state.selectedService.MaDichVu));
        fd.append('NgayChup', state.selectedDate);
        fd.append('KhungGio', state.selectedSlot);
        fd.append('DiaDiem', addr);
        fd.append('GhiChu', note);
        fd.append('AddonIds', state.selectedAddonIds.join(','));
        fd.append('PhiDiChuyen', String(totals.travel));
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
                        + '<button type="button" class="btn btn-primary btn-sm" onclick="switchSection(\'' + targetSec + '\')"><i class="bi bi-list-check"></i> Xem trong danh sách lịch</button>'
                        + '<button type="button" class="btn btn-sm" onclick="window.HamaManualBooking.reset()"><i class="bi bi-plus-circle"></i> Nhập lịch khác</button>'
                        + '</div>'
                    );
                    refreshSlots();
                    if (typeof loadThongKe === 'function') loadThongKe();
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Không thể tạo lịch thủ công. Vui lòng thử lại.'));
                }
            })
            .catch(function () {
                showAlert('error', 'Lỗi kết nối máy chủ khi tạo lịch thủ công.');
            })
            .finally(function () {
                if (submitBtn) {
                    submitBtn.disabled = false;
                    submitBtn.innerHTML = '<i class="bi bi-calendar-plus"></i> Tạo lịch đặt thủ công';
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
                    loadDistricts(this.value).then(updateSummary);
                });
            }
            if ($('mb-quan')) {
                $('mb-quan').addEventListener('change', function () {
                    var pCode = $('mb-tinh') ? $('mb-tinh').value : '';
                    loadWards(pCode, this.value).then(updateSummary);
                });
            }
            if ($('mb-phuong')) $('mb-phuong').addEventListener('change', updateSummary);

            if ($('mb-sonha')) {
                $('mb-sonha').addEventListener('input', function () {
                    updateSummary();
                    var raw = this.value.trim();
                    if (state.autoFillTimer) clearTimeout(state.autoFillTimer);
                    if (!raw) return;
                    state.autoFillTimer = setTimeout(function () {
                        ensureProvincesLoaded().then(function () {
                            var p = detectProvinceInAddress(raw);
                            if (p && $('mb-tinh') && String($('mb-tinh').value) !== String(p.code)) {
                                $('mb-tinh').value = String(p.code);
                                loadDistricts(p.code).then(updateSummary);
                            }
                        });
                    }, 500);
                });
            }
            if ($('mb-btn-calc-dist')) $('mb-btn-calc-dist').addEventListener('click', calculateOutdoorDistance);
            if ($('mb-travel-fee')) {
                $('mb-travel-fee').addEventListener('input', function () {
                    state.travelFee = Math.max(0, parseInt(this.value, 10) || 0);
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
