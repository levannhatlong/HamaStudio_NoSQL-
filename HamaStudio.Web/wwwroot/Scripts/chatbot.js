/* =========================================================
   HAMA STUDIO — AI CHATBOT WIDGET SCRIPT
   Hỗ trợ lưu lịch sử tạm tới khi đăng xuất & nhận tin nhắn Admin real-time
   ========================================================= */
(function () {
    'use strict';

    // Feature-detect native Popover API; load polyfill ONLY when missing
    if (!Object.prototype.hasOwnProperty.call(HTMLElement.prototype, 'popover')) {
        var polyScript = document.createElement('script');
        polyScript.src = 'https://unpkg.com/@oddbird/popover-polyfill@latest/dist/popover.min.js';
        polyScript.async = true;
        document.head.appendChild(polyScript);
    }

    var supportsDisplayTransition;
    function canTransitionDisplay() {
        if (supportsDisplayTransition !== undefined) return supportsDisplayTransition;
        if (!window.CSS || !window.CSS.supports || !window.CSS.supports('transition-behavior', 'allow-discrete') || !document.body) {
            return false;
        }
        var probe = document.createElement('div');
        probe.style.cssText = 'transition: display 1s allow-discrete !important; display: block;';
        document.body.appendChild(probe);
        getComputedStyle(probe).display;
        probe.style.display = 'none';
        supportsDisplayTransition = getComputedStyle(probe).display === 'block';
        probe.remove();
        return supportsDisplayTransition;
    }

    function supportsTopLayerExit() {
        return !!(window.CSS && window.CSS.supports && window.CSS.supports('overlay', 'auto') && canTransitionDisplay());
    }

    function escapeHtml(str) {
        return (str || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function formatBotMarkdown(text) {
        var safe = escapeHtml(text || '');
        safe = safe.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
        safe = safe.replace(/\*([^*]+)\*/g, '<em>$1</em>');
        safe = safe.replace(/`([^`]+)`/g, '<code>$1</code>');

        var lines = safe.split(/\r?\n/);
        var html = '';
        var inList = false;

        lines.forEach(function (line) {
            var trimmed = line.trim();
            if (/^(•|-|\*)\s+/.test(trimmed)) {
                if (!inList) {
                    html += '<ul>';
                    inList = true;
                }
                html += '<li>' + trimmed.replace(/^(•|-|\*)\s+/, '') + '</li>';
            } else {
                if (inList) {
                    html += '</ul>';
                    inList = false;
                }
                if (trimmed.length > 0) {
                    html += (html ? '<br>' : '') + trimmed;
                }
            }
        });

        if (inList) html += '</ul>';
        return html;
    }

    document.addEventListener('DOMContentLoaded', function () {
        var dialog = document.getElementById('hamaChatDialog');
        var fab = document.getElementById('hamaChatFab');
        var fabBadge = document.getElementById('hamaChatFabBadge');
        var closeBtn = document.getElementById('hamaChatCloseBtn');
        var resetBtn = document.getElementById('hamaChatResetBtn');
        var bodyEl = document.getElementById('hamaChatBody');
        var suggBox = document.getElementById('hamaChatSuggestions');
        var suggList = document.getElementById('hamaChatSuggList');
        var toggleSuggBtn = document.getElementById('hamaChatToggleSugg');
        var formEl = document.getElementById('hamaChatForm');
        var inputEl = document.getElementById('hamaChatInput');
        var sendBtn = document.getElementById('hamaChatSendBtn');
        var uploadBtn = document.getElementById('hamaChatUploadBtn');
        var fileInput = document.getElementById('hamaChatFileInput');
        var imgPreviewBar = document.getElementById('hamaChatImgPreviewBar');
        var imgPreviewThumb = document.getElementById('hamaChatImgPreviewThumb');
        var imgPreviewName = document.getElementById('hamaChatImgPreviewName');
        var imgRemoveBtn = document.getElementById('hamaChatImgRemoveBtn');
        var pendingImageFile = null;
        var pendingImageObjectUrl = null;
        var engineLabel = document.getElementById('hamaChatEngineLabel');

        if (!dialog || !fab || !bodyEl || !formEl) return;

        var isSending = false;
        var suggestionsLoaded = false;
        var defaultSuggestions = [];
        var aiBaseLabel = 'Trợ lý Hama • Trực tuyến';
        var lastMessageId = 0;
        var renderedIds = {};
        var isAdminTakeover = false;
        var unreadWhenClosed = 0;
        var pollTimer = null;

        function scrollToBottom() {
            bodyEl.scrollTop = bodyEl.scrollHeight;
        }

        function isDialogOpen() {
            try {
                return dialog.matches(':popover-open');
            } catch (e) {
                return dialog.classList.contains(':popover-open') || dialog.hasAttribute('open');
            }
        }

        function updateUnreadBadge() {
            if (!fabBadge) return;
            if (unreadWhenClosed > 0 && !isDialogOpen()) {
                fabBadge.textContent = unreadWhenClosed > 9 ? '9+' : String(unreadWhenClosed);
                fabBadge.style.display = 'inline-flex';
            } else {
                fabBadge.style.display = 'none';
            }
        }

        function updateHeaderStatus(takeover, adminName) {
            isAdminTakeover = !!takeover;
            if (!engineLabel) return;
            if (isAdminTakeover) {
                engineLabel.textContent = (adminName ? ('Admin ' + adminName) : 'Admin Hama') + ' • Hỗ trợ trực tiếp';
            } else {
                engineLabel.textContent = aiBaseLabel;
            }
        }

        function syncFabVisibility(isOpen) {
            fab.classList.toggle('is-hidden', !!isOpen);
            if (isOpen) {
                fab.setAttribute('aria-hidden', 'true');
                fab.setAttribute('tabindex', '-1');
                unreadWhenClosed = 0;
                updateUnreadBadge();
            } else {
                fab.removeAttribute('aria-hidden');
                fab.removeAttribute('tabindex');
            }
        }

        function startPolling() {
            if (pollTimer) return;
            pollTimer = setInterval(function () {
                if (isSending) return;
                // Poll liên tục khi khung chat mở hoặc đã có hội thoại (nhận tin Admin khi thu gọn)
                if (isDialogOpen() || lastMessageId > 0) {
                    fetchHistory(false);
                }
            }, 2500);
        }

        function openChat() {
            if (isDialogOpen()) return;
            dialog.removeAttribute('data-closing');
            syncFabVisibility(true);
            if (typeof dialog.showPopover === 'function') {
                dialog.showPopover();
            } else {
                dialog.setAttribute('open', '');
                dialog.style.display = 'flex';
            }
            if (!suggestionsLoaded) {
                loadSuggestions();
            }
            fetchHistory(false);
            startPolling();
            setTimeout(function () {
                if (inputEl) inputEl.focus();
                scrollToBottom();
            }, 60);
        }

        function closeChat() {
            if (!isDialogOpen()) {
                syncFabVisibility(false);
                return;
            }
            var doHide = function () {
                if (typeof dialog.hidePopover === 'function') {
                    dialog.hidePopover();
                } else {
                    dialog.removeAttribute('open');
                    dialog.style.display = 'none';
                }
                syncFabVisibility(false);
            };

            if (!supportsTopLayerExit() && typeof dialog.getAnimations === 'function') {
                dialog.setAttribute('data-closing', '');
                var anims = dialog.getAnimations({ subtree: true });
                if (anims.length > 0) {
                    Promise.race([
                        Promise.all(anims.map(function (a) { return a.finished.catch(function () { }); })),
                        new Promise(function (r) { setTimeout(r, 320); })
                    ]).then(function () {
                        if (!dialog.hasAttribute('data-closing')) return;
                        dialog.removeAttribute('data-closing');
                        doHide();
                    });
                    return;
                }
                dialog.removeAttribute('data-closing');
            }
            doHide();
        }

        dialog.addEventListener('toggle', function (e) {
            if (e && e.newState) {
                syncFabVisibility(e.newState === 'open');
            } else {
                syncFabVisibility(isDialogOpen());
            }
        });

        fab.addEventListener('click', function () {
            openChat();
        });

        if (closeBtn) {
            closeBtn.addEventListener('click', function () {
                closeChat();
            });
        }

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && isDialogOpen()) {
                closeChat();
            }
        });

        if (toggleSuggBtn && suggBox) {
            toggleSuggBtn.addEventListener('click', function () {
                var collapsed = suggBox.classList.toggle('collapsed');
                toggleSuggBtn.classList.toggle('active', !collapsed);
                toggleSuggBtn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
            });
        }

        function renderSuggestions(items) {
            if (!suggList) return;
            var list = (items && items.length) ? items : defaultSuggestions;
            suggList.innerHTML = '';
            list.forEach(function (q) {
                var btn = document.createElement('button');
                btn.type = 'button';
                btn.className = 'hama-chat-chip';
                btn.textContent = q;
                btn.addEventListener('click', function () {
                    sendQuestion(q);
                });
                suggList.appendChild(btn);
            });
        }

        function appendWelcomeMessage() {
            bodyEl.innerHTML = '';
            appendBotMessage(
                'Xin chào! Tôi là **Trợ lý AI của Hama Studio**.\nTôi có thể giúp bạn tra cứu **bảng giá gói chụp**, **đặc quyền**, **dịch vụ bổ sung**, **lịch trống** hoặc **lên lịch chụp nhanh** ngay tại đây!\nMẹo đặt lịch nhanh: nhắn **tên gói + ngày + giờ + địa chỉ** (VD: *doanh nhân, ngày mai, 10h, chụp tại studio*).',
                [],
                false,
                null,
                null,
                null
            );
        }

        function loadSuggestions() {
            suggestionsLoaded = true;
            fetch('/Chat/Suggestions')
                .then(function (r) { return r.json(); })
                .then(function (data) {
                    if (data && data.success) {
                        defaultSuggestions = data.suggestions || [];
                        renderSuggestions(defaultSuggestions);
                        aiBaseLabel = data.aiEngine === 'gemini'
                            ? 'AI Gemini • Trực tuyến'
                            : 'Trợ lý Hama • Trực tuyến';
                        if (!isAdminTakeover && engineLabel) {
                            engineLabel.textContent = aiBaseLabel;
                        }
                    }
                })
                .catch(function () {
                    defaultSuggestions = [
                        'Đặt lịch chụp kỷ yếu ngày mai lúc 14h tại Đà Nẵng',
                        'Bảng giá các gói chụp hiện có?',
                        'Quy định đặt lịch và đặt cọc?'
                    ];
                    renderSuggestions(defaultSuggestions);
                });
        }

        function clearPendingImage() {
            pendingImageFile = null;
            if (pendingImageObjectUrl) {
                try { URL.revokeObjectURL(pendingImageObjectUrl); } catch (e) { }
                pendingImageObjectUrl = null;
            }
            if (imgPreviewThumb) imgPreviewThumb.src = '';
            if (imgPreviewBar) imgPreviewBar.hidden = true;
            if (fileInput) fileInput.value = '';
        }

        function setPendingImage(file, label) {
            if (!file) return;
            if (!file.type || file.type.indexOf('image/') !== 0) {
                appendSystemNotice('Vui lòng chỉ chọn hoặc dán tệp hình ảnh (JPG, PNG, GIF, WEBP).', null);
                return;
            }
            if (file.size > 10 * 1024 * 1024) {
                appendSystemNotice('Ảnh vượt quá dung lượng tối đa 10 MB.', null);
                return;
            }
            clearPendingImage();
            pendingImageFile = file;
            pendingImageObjectUrl = URL.createObjectURL(file);
            if (imgPreviewThumb) imgPreviewThumb.src = pendingImageObjectUrl;
            if (imgPreviewName) imgPreviewName.textContent = label || file.name || 'Ảnh đã dán từ clipboard';
            if (imgPreviewBar) imgPreviewBar.hidden = false;
            if (inputEl) inputEl.focus();
        }

        if (uploadBtn && fileInput) {
            uploadBtn.addEventListener('click', function () {
                fileInput.click();
            });
            fileInput.addEventListener('change', function () {
                if (fileInput.files && fileInput.files[0]) {
                    setPendingImage(fileInput.files[0], fileInput.files[0].name);
                }
            });
        }
        if (imgRemoveBtn) {
            imgRemoveBtn.addEventListener('click', clearPendingImage);
        }
        if (dialog) {
            dialog.addEventListener('paste', function (e) {
                var cd = e.clipboardData || window.clipboardData;
                if (!cd || !cd.items) return;
                for (var i = 0; i < cd.items.length; i++) {
                    var item = cd.items[i];
                    if (item && item.type && item.type.indexOf('image/') === 0) {
                        var file = item.getAsFile();
                        if (file) {
                            e.preventDefault();
                            setPendingImage(file, 'Ảnh vừa dán (Clipboard)');
                            break;
                        }
                    }
                }
            });
        }

        function appendImageToBubble(bubble, imageUrl) {
            if (!imageUrl) return;
            var link = document.createElement('a');
            link.href = imageUrl;
            link.target = '_blank';
            link.rel = 'noopener noreferrer';
            link.className = 'hama-chat-msg-img-link';
            var img = document.createElement('img');
            img.src = imageUrl;
            img.alt = 'Ảnh đính kèm';
            img.className = 'hama-chat-msg-img';
            img.loading = 'lazy';
            link.appendChild(img);
            bubble.appendChild(link);
        }

        function appendUserMessage(text, timestamp, msgId, imageUrl) {
            if (msgId && renderedIds[msgId]) return;
            if (msgId) renderedIds[msgId] = true;

            var wrap = document.createElement('div');
            wrap.className = 'hama-chat-msg user';
            var bubble = document.createElement('div');
            bubble.className = 'hama-chat-bubble';
            if (imageUrl) {
                appendImageToBubble(bubble, imageUrl);
            }
            if (text) {
                var txtDiv = document.createElement('div');
                txtDiv.textContent = text;
                bubble.appendChild(txtDiv);
            }
            wrap.appendChild(bubble);
            if (timestamp) {
                var t = document.createElement('span');
                t.className = 'hama-chat-time';
                t.textContent = timestamp;
                wrap.appendChild(t);
            }
            bodyEl.appendChild(wrap);
            scrollToBottom();
        }

        function appendSystemNotice(text, msgId) {
            if (msgId && renderedIds[msgId]) return;
            if (msgId) renderedIds[msgId] = true;

            var wrap = document.createElement('div');
            wrap.className = 'hama-chat-msg system';
            var pill = document.createElement('div');
            pill.className = 'hama-chat-system-pill';
            pill.innerHTML = '<i class="bi bi-info-circle me-1"></i>' + escapeHtml(text);
            wrap.appendChild(pill);
            bodyEl.appendChild(wrap);
            scrollToBottom();
        }

        function appendAdminMessage(text, senderName, timestamp, msgId, imageUrl) {
            if (msgId && renderedIds[msgId]) return;
            if (msgId) renderedIds[msgId] = true;

            var wrap = document.createElement('div');
            wrap.className = 'hama-chat-msg admin';

            var tag = document.createElement('div');
            tag.className = 'hama-chat-sender-tag';
            tag.innerHTML = '<i class="bi bi-headset"></i> ' + escapeHtml(senderName || 'Admin Hama Studio');
            wrap.appendChild(tag);

            var bubble = document.createElement('div');
            bubble.className = 'hama-chat-bubble';
            if (imageUrl) {
                appendImageToBubble(bubble, imageUrl);
            }
            if (text) {
                var txtDiv = document.createElement('div');
                txtDiv.innerHTML = formatBotMarkdown(text);
                bubble.appendChild(txtDiv);
            }
            wrap.appendChild(bubble);

            if (timestamp) {
                var t = document.createElement('span');
                t.className = 'hama-chat-time';
                t.textContent = timestamp;
                wrap.appendChild(t);
            }
            bodyEl.appendChild(wrap);
            scrollToBottom();
        }

        function confirmBookingFromCard(proposal, confirmBtn) {
            if (!proposal || !confirmBtn || confirmBtn.disabled) return;
            var origHtml = confirmBtn.innerHTML;
            confirmBtn.disabled = true;
            confirmBtn.innerHTML = '<span class="spinner-border spinner-border-sm" role="status" aria-hidden="true"></span> Đang lưu...';

            var body = 'serviceId=' + encodeURIComponent(proposal.MaDichVu)
                + '&date=' + encodeURIComponent(proposal.NgayChup)
                + '&slot=' + encodeURIComponent(proposal.KhungGio)
                + '&address=' + encodeURIComponent(proposal.DiaDiem)
                + '&customerName=' + encodeURIComponent(proposal.TenKhach || '')
                + '&customerPhone=' + encodeURIComponent(proposal.SoDienThoai || '');

            fetch('/Chat/ConfirmBooking', {
                method: 'POST',
                headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8' },
                body: body
            })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (res && res.success) {
                    confirmBtn.classList.add('is-confirmed');
                    confirmBtn.innerHTML = '<i class="bi bi-check-circle-fill"></i> Đã xác nhận';
                    if (res.messageId && res.messageId > lastMessageId) lastMessageId = res.messageId;
                    appendBotMessage(
                        res.message || 'Đặt lịch thành công!',
                        [
                            { Label: 'Thanh toán ngay', Url: res.payUrl || '/Booking/MyBookings' },
                            { Label: 'Xem lịch đã đặt', Url: res.myBookingsUrl || '/Booking/MyBookings' }
                        ],
                        false,
                        null,
                        null,
                        res.messageId
                    );
                } else if (res && res.requiresLogin) {
                    confirmBtn.disabled = false;
                    confirmBtn.innerHTML = origHtml;
                    appendBotMessage(
                        res.message || 'Bạn cần đăng nhập để xác nhận đặt lịch.',
                        [
                            { Label: 'Đăng nhập ngay', Url: res.loginUrl || '/Account/Login' },
                            { Label: 'Mở trang Đặt lịch', Url: res.editUrl || proposal.EditUrl }
                        ],
                        false,
                        null,
                        null,
                        null
                    );
                } else {
                    confirmBtn.disabled = false;
                    confirmBtn.innerHTML = origHtml;
                    appendBotMessage((res && res.message) ? res.message : 'Không thể xác nhận lịch lúc này. Bạn vui lòng thử lại hoặc bấm Chỉnh sửa lịch.', [], false, null, null, null);
                }
            })
            .catch(function () {
                confirmBtn.disabled = false;
                confirmBtn.innerHTML = origHtml;
                appendBotMessage('Có lỗi kết nối khi xác nhận lịch. Bạn hãy thử lại hoặc bấm Chỉnh sửa lịch nhé!', [], false, null, null, null);
            });
        }

        function buildBookingProposalCard(proposal) {
            var card = document.createElement('div');
            card.className = 'hama-booking-card';

            var remaining = Math.max(0, (proposal.MaxSlots || 1) - (proposal.BookedCount || 0));
            var badgeHtml = proposal.IsSlotAvailable
                ? '<span class="hama-booking-badge-ok"><i class="bi bi-check-circle-fill me-1"></i>Còn trống (' + remaining + '/' + proposal.MaxSlots + ')</span>'
                : '<span class="hama-booking-badge-full"><i class="bi bi-x-circle-fill me-1"></i>Hết chỗ</span>';

            card.innerHTML =
                '<div class="hama-booking-card-head">' +
                    '<span class="hama-booking-card-title"><i class="bi bi-calendar2-check-fill"></i> Phiếu lịch dự kiến</span>' +
                    badgeHtml +
                '</div>' +
                '<div class="hama-booking-row"><span class="hama-booking-label">Gói chụp</span><span class="hama-booking-val">' + escapeHtml(proposal.TenDichVu) + '</span></div>' +
                '<div class="hama-booking-row"><span class="hama-booking-label">Ngày chụp</span><span class="hama-booking-val">' + escapeHtml(proposal.NgayChupDisplay) + '</span></div>' +
                '<div class="hama-booking-row"><span class="hama-booking-label">Khung giờ</span><span class="hama-booking-val">' + escapeHtml(proposal.KhungGio) + '</span></div>' +
                '<div class="hama-booking-row"><span class="hama-booking-label">Địa điểm</span><span class="hama-booking-val">' + escapeHtml(proposal.DiaDiem) + '</span></div>' +
                (proposal.TenKhach ? '<div class="hama-booking-row"><span class="hama-booking-label">Người đặt</span><span class="hama-booking-val">' + escapeHtml(proposal.TenKhach) + '</span></div>' : '') +
                (proposal.SoDienThoai ? '<div class="hama-booking-row"><span class="hama-booking-label">Số điện thoại</span><span class="hama-booking-val">' + escapeHtml(proposal.SoDienThoai) + '</span></div>' : '') +
                '<div class="hama-booking-row"><span class="hama-booking-label">Giá gói dự kiến</span><span class="hama-booking-val hama-booking-price">' + escapeHtml(proposal.GiaTienText) + '</span></div>';

            if (!proposal.IsSlotAvailable && proposal.AlternativeSlots && proposal.AlternativeSlots.length > 0) {
                var altWrap = document.createElement('div');
                altWrap.className = 'hama-booking-alt-slots';
                proposal.AlternativeSlots.forEach(function (alt) {
                    var chip = document.createElement('button');
                    chip.type = 'button';
                    chip.className = 'hama-chat-chip';
                    chip.textContent = 'Đổi sang ' + alt;
                    chip.addEventListener('click', function () {
                        sendQuestion('Đổi sang khung giờ ' + alt);
                    });
                    altWrap.appendChild(chip);
                });
                card.appendChild(altWrap);
            }

            var actions = document.createElement('div');
            actions.className = 'hama-booking-actions';

            if (proposal.IsSlotAvailable) {
                var btnConfirm = document.createElement('button');
                btnConfirm.type = 'button';
                btnConfirm.className = 'hama-booking-btn-confirm';
                btnConfirm.innerHTML = '<i class="bi bi-check2-circle"></i> Xác nhận lịch';
                btnConfirm.addEventListener('click', function () {
                    confirmBookingFromCard(proposal, btnConfirm);
                });
                actions.appendChild(btnConfirm);
            }

            var btnEdit = document.createElement('a');
            btnEdit.className = 'hama-booking-btn-edit';
            btnEdit.href = proposal.EditUrl || '/Booking';
            btnEdit.innerHTML = '<i class="bi bi-pencil-square"></i> Chỉnh sửa lịch';
            actions.appendChild(btnEdit);

            card.appendChild(actions);
            return card;
        }

        function appendBotMessage(text, quickLinks, needsAdminContact, contactInfo, bookingProposal, msgId, timestamp) {
            if (msgId && renderedIds[msgId]) return;
            if (msgId) renderedIds[msgId] = true;

            var wrap = document.createElement('div');
            wrap.className = 'hama-chat-msg bot';

            var bubble = document.createElement('div');
            bubble.className = 'hama-chat-bubble';
            bubble.innerHTML = formatBotMarkdown(text);
            wrap.appendChild(bubble);

            if (bookingProposal) {
                wrap.appendChild(buildBookingProposalCard(bookingProposal));
            }

            if (needsAdminContact && contactInfo) {
                var card = document.createElement('div');
                card.className = 'hama-admin-card';
                card.innerHTML =
                    '<div class="hama-admin-card-title"><i class="bi bi-headset"></i> Liên hệ Admin Hama Studio</div>' +
                    '<div class="hama-admin-card-row"><i class="bi bi-telephone-fill"></i><span>Hotline / Zalo: <a href="tel:' + escapeHtml(contactInfo.PhoneRaw || contactInfo.Phone) + '">' + escapeHtml(contactInfo.Phone) + '</a></span></div>' +
                    '<div class="hama-admin-card-row"><i class="bi bi-envelope-fill"></i><span>Email: <a href="mailto:' + escapeHtml(contactInfo.Email) + '">' + escapeHtml(contactInfo.Email) + '</a></span></div>' +
                    '<div class="hama-admin-card-row"><i class="bi bi-geo-alt-fill"></i><span>' + escapeHtml(contactInfo.Address) + '</span></div>' +
                    '<div class="hama-admin-card-row"><i class="bi bi-clock-fill"></i><span>' + escapeHtml(contactInfo.Hours) + '</span></div>' +
                    '<div class="hama-admin-card-actions">' +
                        '<a class="hama-admin-cta" href="' + escapeHtml(contactInfo.ContactPageUrl || '/Home/About#contact-section') + '"><i class="bi bi-send me-1"></i> Gửi tin cho Admin</a>' +
                        '<a class="hama-admin-cta secondary" href="tel:' + escapeHtml(contactInfo.PhoneRaw || contactInfo.Phone) + '"><i class="bi bi-telephone me-1"></i> Gọi ngay</a>' +
                    '</div>';
                wrap.appendChild(card);
            }

            if (quickLinks && quickLinks.length > 0) {
                var linksWrap = document.createElement('div');
                linksWrap.className = 'hama-chat-links';
                quickLinks.forEach(function (lnk) {
                    if (!lnk || !lnk.Url) return;
                    if (needsAdminContact && lnk.Url === '/Home/About#contact-section') return;
                    var a = document.createElement('a');
                    a.className = 'hama-chat-link-btn';
                    a.href = lnk.Url;
                    a.innerHTML = escapeHtml(lnk.Label) + ' <i class="bi bi-arrow-right-short"></i>';
                    linksWrap.appendChild(a);
                });
                if (linksWrap.children.length > 0) {
                    wrap.appendChild(linksWrap);
                }
            }

            if (timestamp) {
                var t = document.createElement('span');
                t.className = 'hama-chat-time';
                t.textContent = timestamp;
                wrap.appendChild(t);
            }

            bodyEl.appendChild(wrap);
            scrollToBottom();
        }

        function renderHistoryMessages(messages, isInitialLoad) {
            if (!messages || !messages.length) return;
            var addedNonUser = 0;

            messages.forEach(function (m) {
                if (m.Id && m.Id > lastMessageId) {
                    lastMessageId = m.Id;
                }
                if (renderedIds[m.Id]) return;

                if (m.Sender === 'user') {
                    appendUserMessage(m.Text, m.Timestamp, m.Id, m.ImageUrl);
                } else if (m.Sender === 'admin') {
                    appendAdminMessage(m.Text, m.SenderName, m.Timestamp, m.Id, m.ImageUrl);
                    addedNonUser++;
                } else if (m.Sender === 'system') {
                    appendSystemNotice(m.Text, m.Id);
                } else {
                    appendBotMessage(m.Text, m.QuickLinks || [], !!m.NeedsAdminContact, m.ContactInfo || null, m.BookingProposal || null, m.Id, m.Timestamp);
                    addedNonUser++;
                }
            });

            if (isInitialLoad && messages.length > 0 && suggBox) {
                suggBox.classList.add('collapsed');
                if (toggleSuggBtn) {
                    toggleSuggBtn.classList.remove('active');
                    toggleSuggBtn.setAttribute('aria-expanded', 'false');
                }
            }

            if (!isInitialLoad && addedNonUser > 0 && !isDialogOpen()) {
                unreadWhenClosed += addedNonUser;
                updateUnreadBadge();
            }
        }

        function fetchHistory(isInitialLoad) {
            fetch('/Chat/History?afterId=' + lastMessageId)
                .then(function (r) { return r.json(); })
                .then(function (data) {
                    if (!data || !data.success) return;
                    if (data.clearedBeforeId && data.clearedBeforeId > lastMessageId) {
                        lastMessageId = data.clearedBeforeId;
                    }
                    updateHeaderStatus(data.isAdminTakeover, data.assignedAdminName);
                    if (data.messages && data.messages.length > 0) {
                        renderHistoryMessages(data.messages, isInitialLoad);
                        startPolling();
                    }
                })
                .catch(function () { });
        }

        function appendTyping() {
            var wrap = document.createElement('div');
            wrap.className = 'hama-chat-msg bot';
            wrap.id = 'hamaChatTyping';
            wrap.innerHTML = '<div class="hama-chat-bubble"><div class="hama-typing" aria-label="Đang trả lời"><span></span><span></span><span></span></div></div>';
            bodyEl.appendChild(wrap);
            scrollToBottom();
        }

        function removeTyping() {
            var t = document.getElementById('hamaChatTyping');
            if (t) t.remove();
        }

        async function sendQuestion(text) {
            var q = (text || '').trim();
            var fileToSend = pendingImageFile;
            if ((!q && !fileToSend) || isSending) return;

            isSending = true;
            if (sendBtn) sendBtn.disabled = true;
            if (uploadBtn) uploadBtn.disabled = true;
            if (inputEl) inputEl.value = '';

            if (suggBox && !suggBox.classList.contains('collapsed')) {
                suggBox.classList.add('collapsed');
                if (toggleSuggBtn) {
                    toggleSuggBtn.classList.remove('active');
                    toggleSuggBtn.setAttribute('aria-expanded', 'false');
                }
            }

            var uploadedImageUrl = '';
            if (fileToSend) {
                try {
                    var upFd = new FormData();
                    upFd.append('file', fileToSend, fileToSend.name || 'pasted-image.png');
                    var upRes = await fetch('/Chat/UploadImage', { method: 'POST', body: upFd });
                    var upJson = await upRes.json();
                    if (!upJson || !upJson.success || !upJson.imageUrl) {
                        isSending = false;
                        if (sendBtn) sendBtn.disabled = false;
                        if (uploadBtn) uploadBtn.disabled = false;
                        appendSystemNotice((upJson && upJson.message) || 'Tải ảnh lên thất bại. Vui lòng thử lại.', null);
                        return;
                    }
                    uploadedImageUrl = upJson.imageUrl;
                    clearPendingImage();
                } catch (err) {
                    isSending = false;
                    if (sendBtn) sendBtn.disabled = false;
                    if (uploadBtn) uploadBtn.disabled = false;
                    appendSystemNotice('Lỗi kết nối khi tải ảnh lên. Vui lòng thử lại.', null);
                    return;
                }
            }

            appendUserMessage(q, null, null, uploadedImageUrl);
            if (!isAdminTakeover) {
                appendTyping();
            }

            var currentLang = 'vi';
            try {
                if (window.HamaI18n && typeof window.HamaI18n.get === 'function') {
                    currentLang = window.HamaI18n.get() || 'vi';
                }
            } catch (e) { }

            fetch('/Chat/Ask', {
                method: 'POST',
                headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8' },
                body: 'message=' + encodeURIComponent(q)
                    + '&lang=' + encodeURIComponent(currentLang)
                    + (uploadedImageUrl ? '&imageUrl=' + encodeURIComponent(uploadedImageUrl) : '')
            })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                removeTyping();
                isSending = false;
                if (sendBtn) sendBtn.disabled = false;
                if (uploadBtn) uploadBtn.disabled = false;

                if (res && res.success) {
                    if (res.userMessageId) {
                        renderedIds[res.userMessageId] = true;
                        if (res.userMessageId > lastMessageId) lastMessageId = res.userMessageId;
                    }
                    startPolling();

                    if (res.handledByAdmin) {
                        updateHeaderStatus(true, res.assignedAdminName);
                        return;
                    }

                    updateHeaderStatus(false, '');
                    if (res.replyMessageId && res.replyMessageId > lastMessageId) {
                        lastMessageId = res.replyMessageId;
                    }

                    appendBotMessage(
                        res.reply,
                        res.quickLinks || [],
                        !!res.needsAdminContact,
                        res.contactInfo || null,
                        res.bookingProposal || null,
                        res.replyMessageId,
                        res.replyTimestamp
                    );

                    if (res.followUpSuggestions && res.followUpSuggestions.length > 0) {
                        renderSuggestions(res.followUpSuggestions);
                        if (suggBox && (res.bookingProposal == null || !res.bookingProposal.IsSlotAvailable)) {
                            suggBox.classList.remove('collapsed');
                            if (toggleSuggBtn) {
                                toggleSuggBtn.classList.add('active');
                                toggleSuggBtn.setAttribute('aria-expanded', 'true');
                            }
                        }
                    }
                } else {
                    appendBotMessage((res && res.message) ? res.message : 'Xin lỗi, tôi chưa nhận được câu trả lời. Bạn vui lòng thử lại nhé!', [], false, null, null, null);
                }
            })
            .catch(function () {
                removeTyping();
                isSending = false;
                if (sendBtn) sendBtn.disabled = false;
                if (uploadBtn) uploadBtn.disabled = false;
                appendBotMessage('Mất kết nối tạm thời tới trợ lý AI. Bạn vui lòng thử lại hoặc liên hệ trực tiếp Admin nhé!', [], true, {
                    Phone: '+84 336 486 377',
                    PhoneRaw: '+84336486377',
                    Email: 'hello@hamastudio.vn',
                    Address: '123 Võ Nguyên Giáp, Quận Ngũ Hành Sơn, Đà Nẵng',
                    Hours: '08:00 - 21:00 (Hằng ngày)',
                    ContactPageUrl: '/Home/About#contact-section'
                }, null, null);
            });
        }

        formEl.addEventListener('submit', function (e) {
            e.preventDefault();
            sendQuestion(inputEl ? inputEl.value : '');
        });

        var confirmOverlay = document.getElementById('hamaChatConfirmOverlay');
        var confirmCancelBtn = document.getElementById('hamaChatConfirmCancel');
        var confirmOkBtn = document.getElementById('hamaChatConfirmOk');

        function openResetConfirm() {
            if (!confirmOverlay) {
                executeUserChatReset();
                return;
            }
            confirmOverlay.hidden = false;
            if (confirmCancelBtn) confirmCancelBtn.focus();
        }

        function closeResetConfirm() {
            if (confirmOverlay) confirmOverlay.hidden = true;
        }

        function executeUserChatReset() {
            if (pollTimer) {
                clearInterval(pollTimer);
                pollTimer = null;
            }
            if (resetBtn) resetBtn.disabled = true;
            if (confirmOkBtn) {
                confirmOkBtn.disabled = true;
                confirmOkBtn.innerHTML = '<span class="spinner-border spinner-border-sm" role="status" aria-hidden="true"></span> Đang xóa...';
            }

            fetch('/Chat/Reset', { method: 'POST' })
                .then(function (r) { return r.json(); })
                .then(function (res) {
                    if (res && res.clearedBeforeId && res.clearedBeforeId > lastMessageId) {
                        lastMessageId = res.clearedBeforeId;
                    }
                })
                .catch(function () { })
                .finally(function () {
                    closeResetConfirm();
                    if (resetBtn) resetBtn.disabled = false;
                    if (confirmOkBtn) {
                        confirmOkBtn.disabled = false;
                        confirmOkBtn.innerHTML = '<i class="bi bi-trash3"></i> Xóa ngay';
                    }
                    renderedIds = {};
                    unreadWhenClosed = 0;
                    updateUnreadBadge();
                    appendWelcomeMessage();
                    renderSuggestions(defaultSuggestions);
                    if (suggBox) {
                        suggBox.classList.remove('collapsed');
                        if (toggleSuggBtn) {
                            toggleSuggBtn.classList.add('active');
                            toggleSuggBtn.setAttribute('aria-expanded', 'true');
                        }
                    }
                    startPolling();
                });
        }

        if (resetBtn) {
            resetBtn.addEventListener('click', function () {
                openResetConfirm();
            });
        }

        if (confirmCancelBtn) {
            confirmCancelBtn.addEventListener('click', closeResetConfirm);
        }

        if (confirmOkBtn) {
            confirmOkBtn.addEventListener('click', executeUserChatReset);
        }

        if (confirmOverlay) {
            confirmOverlay.addEventListener('click', function (e) {
                if (e.target === confirmOverlay) closeResetConfirm();
            });
            dialog.addEventListener('keydown', function (e) {
                if (e.key === 'Escape' && !confirmOverlay.hidden) {
                    e.preventDefault();
                    e.stopPropagation();
                    closeResetConfirm();
                }
            });
        }

        // Khởi tạo lời chào và tự khôi phục lịch sử chat từ MongoDB ChatHistory nếu có
        appendWelcomeMessage();
        fetchHistory(true);
    });
})();
