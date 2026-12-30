/* In-app notifications: bell, badge, dropdown, toast and a LOUD sound for NEW notifications.
 *
 * "Genuine" rules:
 *   - Everything shown comes from the server (Notifications table); nothing is faked client-side.
 *   - The sound/toast play only for unread notifications the user has not already been alerted about
 *     (tracked per user in localStorage), never repeatedly for old ones.
 */
(function () {
    'use strict';

    var root = document.getElementById('lpNotify');
    if (!root) return; // not signed in

    var cfg = {
        userId: root.dataset.user || 'anon',
        pollUrl: root.dataset.pollUrl,
        markAllUrl: root.dataset.markAllUrl,
        soundUrl: root.dataset.sound,
        pollMs: 8000
    };

    var KEY_ALERTED = 'lp_alerted_' + cfg.userId;
    var KEY_MUTED = 'lp_muted_' + cfg.userId;
    var baseTitle = document.title.replace(/^\(\d+\)\s*/, '');

    var el = {
        btn: document.getElementById('lpBellBtn'),
        badge: document.getElementById('lpBadge'),
        panel: document.getElementById('lpPanel'),
        list: document.getElementById('lpList'),
        empty: document.getElementById('lpEmpty'),
        markAll: document.getElementById('lpMarkAll'),
        mute: document.getElementById('lpMute'),
        muteIcon: document.getElementById('lpMuteIcon'),
        test: document.getElementById('lpTest'),
        desktop: document.getElementById('lpDesktop'),
        soundHint: document.getElementById('lpSoundHint')
    };

    // ---------- sound ----------
    var audio = new Audio(cfg.soundUrl);
    audio.preload = 'auto';
    audio.volume = 1.0; // maximum

    var pendingSound = false;

    function isMuted() { return localStorage.getItem(KEY_MUTED) === '1'; }

    function playSound() {
        if (isMuted()) return;
        try {
            audio.currentTime = 0;
            var p = audio.play();
            if (p && p.catch) {
                p.then(function () {
                    pendingSound = false;
                    el.soundHint.classList.add('d-none');
                }).catch(function () {
                    // Browser autoplay policy: sound needs one click/keypress on this page first.
                    pendingSound = true;
                    el.soundHint.classList.remove('d-none');
                });
            }
        } catch (e) { /* ignore */ }
    }

    function unlockOnGesture() {
        // First click / key / touch on the page: if a sound was waiting, play it now.
        if (pendingSound) playSound();
        else {
            // Prime the audio element silently so later alerts are allowed to play.
            var prev = audio.volume;
            audio.volume = 0;
            var p = audio.play();
            if (p && p.then) p.then(function () { audio.pause(); audio.currentTime = 0; audio.volume = prev; })
                              .catch(function () { audio.volume = prev; });
            else audio.volume = prev;
        }
    }
    ['click', 'keydown', 'touchstart'].forEach(function (ev) {
        document.addEventListener(ev, unlockOnGesture, { once: true, passive: true });
    });

    function refreshMuteUi() {
        var muted = isMuted();
        el.muteIcon.className = 'fas ' + (muted ? 'fa-volume-mute' : 'fa-volume-up');
        el.mute.title = muted ? 'Sound is off - click to turn on' : 'Sound is on - click to turn off';
        el.mute.classList.toggle('lp-muted', muted);
    }

    // ---------- helpers ----------
    function timeAgo(iso) {
        var s = Math.max(0, Math.floor((Date.now() - new Date(iso).getTime()) / 1000));
        if (s < 45) return 'just now';
        if (s < 3600) return Math.floor(s / 60) + ' min ago';
        if (s < 86400) return Math.floor(s / 3600) + ' h ago';
        return Math.floor(s / 86400) + ' d ago';
    }

    function iconFor(type) {
        switch (type) {
            case 'Leave': return 'fa-calendar-check';
            case 'Notice': return 'fa-bullhorn';
            case 'Registration': return 'fa-user-plus';
            default: return 'fa-bell';
        }
    }

    function token() {
        var t = document.querySelector('#lpAntiForgery input[name="__RequestVerificationToken"]');
        return t ? t.value : '';
    }

    // ---------- render ----------
    function render(data) {
        var unread = data.unread || 0;

        el.badge.textContent = unread > 99 ? '99+' : unread;
        el.badge.classList.toggle('d-none', unread === 0);
        document.title = (unread > 0 ? '(' + unread + ') ' : '') + baseTitle;

        el.list.innerHTML = '';
        (data.items || []).forEach(function (n) {
            var a = document.createElement('a');
            a.className = 'lp-item' + (n.isRead ? '' : ' lp-unread');
            a.href = n.url;

            var ic = document.createElement('span');
            ic.className = 'lp-item-icon lp-type-' + n.type;
            var i = document.createElement('i');
            i.className = 'fas ' + iconFor(n.type);
            ic.appendChild(i);

            var body = document.createElement('span');
            body.className = 'lp-item-body';
            var t = document.createElement('strong');
            t.textContent = n.title;                 // textContent: user-typed text is never parsed as HTML
            var m = document.createElement('span');
            m.className = 'lp-item-msg';
            m.textContent = n.message;
            var tm = document.createElement('small');
            tm.textContent = timeAgo(n.created);
            body.appendChild(t); body.appendChild(m); body.appendChild(tm);

            a.appendChild(ic); a.appendChild(body);
            el.list.appendChild(a);
        });
        el.empty.classList.toggle('d-none', (data.items || []).length > 0);
    }

    // ---------- alerting ----------
    function alertForNew(data) {
        var last = parseInt(localStorage.getItem(KEY_ALERTED) || '0', 10);
        var fresh = (data.items || []).filter(function (n) { return !n.isRead && n.id > last; });

        if (fresh.length === 0) {
            if (data.latestUnreadId > last) localStorage.setItem(KEY_ALERTED, String(data.latestUnreadId));
            return;
        }

        // Remember first, so a second open tab does not play the same alert again.
        localStorage.setItem(KEY_ALERTED, String(Math.max(last, data.latestUnreadId)));

        playSound();
        shake();
        showToast(fresh);
        showDesktop(fresh);
    }

    function shake() {
        el.btn.classList.remove('lp-ring');
        void el.btn.offsetWidth;
        el.btn.classList.add('lp-ring');
    }

    function showToast(fresh) {
        if (typeof Swal === 'undefined') return;
        var newest = fresh[0];
        var many = fresh.length > 1;
        Swal.fire({
            toast: true,
            position: 'top-end',
            icon: 'info',
            title: many ? fresh.length + ' new notifications' : newest.title,
            text: many ? newest.title : newest.message,
            showConfirmButton: false,
            showCloseButton: true,
            timer: 9000,
            timerProgressBar: true,
            didOpen: function (toast) {
                toast.style.cursor = 'pointer';
                toast.addEventListener('click', function (e) {
                    if (e.target.closest('.swal2-close')) return;
                    window.location.href = many ? '/Notifications' : newest.url;
                });
            }
        });
    }

    function showDesktop(fresh) {
        // Desktop alert: the operating system plays its own sound, so it still gets
        // through when the browser blocks audio or the tab is in the background.
        if (!('Notification' in window) || Notification.permission !== 'granted') return;
        if (!document.hidden) return;
        var newest = fresh[0];
        try {
            var n = new Notification(fresh.length > 1 ? fresh.length + ' new notifications' : newest.title, {
                body: fresh.length > 1 ? newest.title : newest.message,
                tag: 'lp-notify',
                requireInteraction: false
            });
            n.onclick = function () { window.focus(); window.location.href = fresh.length > 1 ? '/Notifications' : newest.url; n.close(); };
        } catch (e) { /* ignore */ }
    }

    // ---------- polling ----------
    var busy = false;
    function poll() {
        if (busy) return;
        busy = true;
        fetch(cfg.pollUrl, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
            .then(function (data) { render(data); alertForNew(data); })
            .catch(function () { /* offline / signed out: try again on the next tick */ })
            .then(function () { busy = false; });
    }

    // ---------- UI wiring ----------
    function togglePanel(force) {
        var open = typeof force === 'boolean' ? force : !el.panel.classList.contains('lp-open');
        el.panel.classList.toggle('lp-open', open);
        el.btn.setAttribute('aria-expanded', open ? 'true' : 'false');
        if (open) poll();
    }

    el.btn.addEventListener('click', function (e) { e.stopPropagation(); togglePanel(); });
    document.addEventListener('click', function (e) { if (!root.contains(e.target)) togglePanel(false); });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') togglePanel(false); });

    el.markAll.addEventListener('click', function () {
        fetch(cfg.markAllUrl, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'RequestVerificationToken': token() }
        }).then(poll);
    });

    el.mute.addEventListener('click', function () {
        localStorage.setItem(KEY_MUTED, isMuted() ? '0' : '1');
        refreshMuteUi();
        if (!isMuted()) playSound();
    });

    el.test.addEventListener('click', function () { var was = isMuted(); if (was) localStorage.setItem(KEY_MUTED, '0'); playSound(); if (was) localStorage.setItem(KEY_MUTED, '1'); });

    if ('Notification' in window && Notification.permission === 'default') {
        el.desktop.classList.remove('d-none');
        el.desktop.addEventListener('click', function () {
            Notification.requestPermission().then(function () { el.desktop.classList.add('d-none'); });
        });
    }

    refreshMuteUi();
    poll();
    setInterval(poll, cfg.pollMs);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) poll(); });
})();
