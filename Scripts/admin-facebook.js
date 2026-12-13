(function () {
    'use strict';

    var state = {
        initialized: false,
        config: null
    };

    function $(id) { return document.getElementById(id); }

    function escHtml(str) {
        return String(str || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function showAlert(type, html) {
        var box = $('fb-alert');
        if (!box) return;
        box.className = 'mb-alert ' + type;
        box.innerHTML = html;
        box.style.display = 'block';
    }

    function hideAlert() {
        var box = $('fb-alert');
        if (box) box.style.display = 'none';
    }

    function applyConfigToUI(cfg, oauthPages, oauthError, oauthNotice) {
        state.config = cfg || {};
        if (oauthError) showAlert('error', escHtml(oauthError));
        else if (oauthNotice) showAlert('success', escHtml(oauthNotice));

        var badge = $('fb-status-badge');
        var subText = $('fb-status-sub');
        var btnTest = $('fb-btn-test');
        var btnSub = $('fb-btn-subscribe');
        var btnDisc = $('fb-btn-disconnect');
        var autoCb = $('fb-auto-ai');

        if (badge) {
            if (cfg.isConnected) {
                badge.className = 'fb-badge connected';
                badge.textContent = 'Đã kết nối';
            } else {
                badge.className = 'fb-badge';
                badge.textContent = 'Chưa kết nối';
            }
        }

        if (subText) {
            if (cfg.isConnected) {
                var pageLabel = cfg.pageName ? (cfg.pageName + ' (ID: ' + cfg.pageId + ')') : ('Page ID: ' + cfg.pageId);
                var subLabel = cfg.isWebhookSubscribed ? 'Webhook đã đăng ký' : 'Chưa subscribe webhook';
                subText.innerHTML = '<strong>' + escHtml(pageLabel) + '</strong> • ' + escHtml(subLabel) + ' • Cập nhật ' + escHtml(cfg.updatedAt || '');
            } else {
                subText.textContent = 'Kết nối Fanpage bằng Page Access Token hoặc Facebook OAuth để nhận và trả lời tin nhắn Messenger tại Chat box.';
            }
        }

        if (autoCb) autoCb.checked = !!cfg.autoAiReply;
        if (btnTest) btnTest.disabled = !cfg.pageId || !cfg.hasPageToken;
        if (btnSub) btnSub.disabled = !cfg.pageId || !cfg.hasPageToken;
        if (btnDisc) btnDisc.style.display = cfg.isConnected ? 'inline-flex' : 'none';

        if ($('fb-page-id')) $('fb-page-id').value = cfg.pageId || '';
        if ($('fb-page-name')) $('fb-page-name').value = cfg.pageName || '';
        if ($('fb-page-token')) {
            $('fb-page-token').value = cfg.hasPageToken ? (cfg.maskedPageToken || '') : '';
            $('fb-page-token').placeholder = cfg.hasPageToken ? 'Đang dùng token đã lưu (dán mới nếu muốn đổi)' : 'Dán Page Access Token từ Meta Developers';
        }
        if ($('fb-app-id')) $('fb-app-id').value = cfg.appId || '';
        if ($('fb-app-secret')) {
            $('fb-app-secret').value = cfg.hasAppSecret ? (cfg.maskedAppSecret || '') : '';
            $('fb-app-secret').placeholder = cfg.hasAppSecret ? 'Đã lưu App Secret (dán mới nếu muốn đổi)' : 'App Secret (tùy chọn để verify chữ ký & OAuth)';
        }
        if ($('fb-verify-token')) $('fb-verify-token').value = cfg.verifyToken || '';
        if ($('fb-graph-url')) $('fb-graph-url').value = cfg.graphBaseUrl || 'https://graph.facebook.com/v21.0';
        if ($('fb-webhook-url')) $('fb-webhook-url').value = cfg.webhookUrl || (window.location.origin + '/MetaWebhook');
        if ($('fb-oauth-redirect')) $('fb-oauth-redirect').textContent = cfg.oauthRedirectUri || (window.location.origin + '/Admin/FacebookOAuthCallback');

        var errBox = $('fb-last-error');
        if (errBox) {
            if (cfg.lastError) {
                errBox.style.display = 'block';
                errBox.textContent = 'Lỗi gần nhất: ' + cfg.lastError;
            } else {
                errBox.style.display = 'none';
            }
        }

        var oauthBtn = $('fb-btn-oauth');
        if (oauthBtn) {
            oauthBtn.title = cfg.oauthReady
                ? 'Đăng nhập Facebook và chọn Fanpage'
                : 'Cần nhập App ID và App Secret trước khi dùng OAuth';
        }

        var picker = $('fb-oauth-picker');
        var pickerList = $('fb-oauth-pages');
        if (picker && pickerList) {
            if (oauthPages && oauthPages.length) {
                var h = '';
                oauthPages.forEach(function (p) {
                    h += '<button type="button" class="fb-oauth-page-btn" data-page-id="' + escHtml(p.pageId) + '">';
                    h += '<span><strong>' + escHtml(p.pageName || 'Fanpage') + '</strong><small>ID: ' + escHtml(p.pageId) + '</small></span>';
                    h += '<span class="btn btn-primary btn-sm">Chọn</span>';
                    h += '</button>';
                });
                pickerList.innerHTML = h;
                picker.style.display = 'block';
                pickerList.querySelectorAll('.fb-oauth-page-btn').forEach(function (btn) {
                    btn.addEventListener('click', function () {
                        selectOAuthPage(this.getAttribute('data-page-id'));
                    });
                });
            } else {
                picker.style.display = 'none';
            }
        }
    }

    function loadConfig() {
        fetch('/Admin/GetFacebookConfig')
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    applyConfigToUI(res.config, res.oauthPages, res.oauthError, res.oauthNotice);
                }
            })
            .catch(function () {
                showAlert('error', 'Không thể tải cấu hình Facebook.');
            });
    }

    function saveConfig(e) {
        if (e) e.preventDefault();
        hideAlert();

        var fd = new FormData();
        fd.append('pageId', ($('fb-page-id') && $('fb-page-id').value) || '');
        fd.append('pageName', ($('fb-page-name') && $('fb-page-name').value) || '');
        fd.append('pageAccessToken', ($('fb-page-token') && $('fb-page-token').value) || '');
        fd.append('appId', ($('fb-app-id') && $('fb-app-id').value) || '');
        fd.append('appSecret', ($('fb-app-secret') && $('fb-app-secret').value) || '');
        fd.append('verifyToken', ($('fb-verify-token') && $('fb-verify-token').value) || '');
        fd.append('graphBaseUrl', ($('fb-graph-url') && $('fb-graph-url').value) || '');
        fd.append('autoAiReply', ($('fb-auto-ai') && $('fb-auto-ai').checked) ? 'true' : 'false');

        var btn = $('fb-btn-save');
        if (btn) btn.disabled = true;

        fetch('/Admin/SaveFacebookConfig', { method: 'POST', body: fd })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (btn) btn.disabled = false;
                if (res && res.success) {
                    showAlert('success', escHtml(res.message));
                    loadConfig();
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Lưu cấu hình thất bại.'));
                }
            })
            .catch(function () {
                if (btn) btn.disabled = false;
                showAlert('error', 'Lỗi kết nối khi lưu cấu hình.');
            });
    }

    function testConnection() {
        hideAlert();
        var btn = $('fb-btn-test');
        if (btn) { btn.disabled = true; btn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang kiểm tra...'; }

        fetch('/Admin/TestFacebookConnection', { method: 'POST' })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    showAlert('success', '<i class="bi bi-check-circle-fill"></i> ' + escHtml(res.message));
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Kiểm tra kết nối thất bại.'));
                }
                loadConfig();
            })
            .catch(function () {
                showAlert('error', 'Lỗi kết nối máy chủ.');
            })
            .finally(function () {
                if (btn) { btn.disabled = false; btn.innerHTML = '<i class="bi bi-plug"></i> Kiểm tra kết nối'; }
            });
    }

    function subscribeWebhook() {
        hideAlert();
        var btn = $('fb-btn-subscribe');
        if (btn) { btn.disabled = true; btn.innerHTML = '<i class="bi bi-hourglass-split"></i> Đang đăng ký...'; }

        fetch('/Admin/SubscribeFacebookWebhook', { method: 'POST' })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    showAlert('success', '<i class="bi bi-check-circle-fill"></i> ' + escHtml(res.message));
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Đăng ký webhook thất bại.'));
                }
                loadConfig();
            })
            .catch(function () {
                showAlert('error', 'Lỗi kết nối máy chủ.');
            })
            .finally(function () {
                if (btn) { btn.disabled = false; btn.innerHTML = '<i class="bi bi-broadcast"></i> Đăng ký Webhook Page'; }
            });
    }

    function disconnect() {
        if (!confirm('Ngắt kết nối Fanpage Facebook khỏi Hama Studio?')) return;
        hideAlert();
        fetch('/Admin/DisconnectFacebook', { method: 'POST' })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    showAlert('success', escHtml(res.message));
                }
                loadConfig();
            });
    }

    function toggleAutoAi() {
        var cb = $('fb-auto-ai');
        if (!cb) return;
        var fd = new FormData();
        fd.append('enabled', cb.checked ? 'true' : 'false');
        fetch('/Admin/ToggleFacebookAutoAi', { method: 'POST', body: fd })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    showAlert('success', escHtml(res.message));
                }
            });
    }

    function selectOAuthPage(pageId) {
        var fd = new FormData();
        fd.append('pageId', pageId);
        fetch('/Admin/SelectFacebookOAuthPage', { method: 'POST', body: fd })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    showAlert('success', escHtml(res.message));
                    loadConfig();
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Không thể chọn Fanpage.'));
                }
            });
    }

    function simulateInbound(e) {
        if (e) e.preventDefault();
        var name = ($('fb-sim-name') && $('fb-sim-name').value) || '';
        var msg = ($('fb-sim-msg') && $('fb-sim-msg').value) || '';
        if (!msg.trim()) {
            showAlert('error', 'Nhập nội dung tin nhắn test.');
            return;
        }

        var btn = $('fb-btn-sim');
        if (btn) btn.disabled = true;

        var fd = new FormData();
        fd.append('senderName', name);
        fd.append('message', msg);

        fetch('/Admin/SimulateFacebookInbound', { method: 'POST', body: fd })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (btn) btn.disabled = false;
                if (res && res.success) {
                    if ($('fb-sim-msg')) $('fb-sim-msg').value = '';
                    showAlert(
                        'success',
                        '<strong>' + escHtml(res.message) + '</strong>'
                        + (res.aiReply ? '<div style="margin-top:6px;font-size:11.5px">AI đã tự trả lời: <em>' + escHtml(res.aiReply) + '</em></div>' : '')
                        + '<div style="margin-top:8px"><button type="button" class="btn btn-primary btn-sm" onclick="switchSection(\'chatbox\')"><i class="bi bi-chat-dots"></i> Mở Chat box</button></div>'
                    );
                    if (typeof loadChatSessions === 'function') loadChatSessions(false);
                } else {
                    showAlert('error', escHtml((res && res.message) || 'Không thể giả lập tin nhắn.'));
                }
            })
            .catch(function () {
                if (btn) btn.disabled = false;
                showAlert('error', 'Lỗi kết nối máy chủ.');
            });
    }

    function copyText(inputId, btnEl) {
        var el = $(inputId);
        if (!el) return;
        var val = el.value || el.textContent || '';
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(val);
        } else {
            el.select && el.select();
            document.execCommand('copy');
        }
        if (btnEl) {
            var old = btnEl.innerHTML;
            btnEl.innerHTML = '<i class="bi bi-check"></i> Đã chép';
            setTimeout(function () { btnEl.innerHTML = old; }, 1500);
        }
    }

    function init() {
        if (!state.initialized) {
            state.initialized = true;
            if ($('fb-form')) $('fb-form').addEventListener('submit', saveConfig);
            if ($('fb-btn-test')) $('fb-btn-test').addEventListener('click', testConnection);
            if ($('fb-btn-subscribe')) $('fb-btn-subscribe').addEventListener('click', subscribeWebhook);
            if ($('fb-btn-disconnect')) $('fb-btn-disconnect').addEventListener('click', disconnect);
            if ($('fb-auto-ai')) $('fb-auto-ai').addEventListener('change', toggleAutoAi);
            if ($('fb-sim-form')) $('fb-sim-form').addEventListener('submit', simulateInbound);
            if ($('fb-btn-oauth')) {
                $('fb-btn-oauth').addEventListener('click', function () {
                    if (!state.config || !state.config.oauthReady) {
                        showAlert('error', 'Vui lòng nhập <b>Meta App ID</b> và <b>App Secret</b> rồi bấm <b>Lưu cấu hình</b> trước khi kết nối qua Facebook OAuth.');
                        return;
                    }
                    window.location.href = '/Admin/FacebookOAuthStart';
                });
            }
            if ($('fb-copy-webhook')) $('fb-copy-webhook').addEventListener('click', function () { copyText('fb-webhook-url', this); });
            if ($('fb-copy-verify')) $('fb-copy-verify').addEventListener('click', function () { copyText('fb-verify-token', this); });
        }
        loadConfig();
    }

    window.HamaFacebookConnect = { init: init };
})();
