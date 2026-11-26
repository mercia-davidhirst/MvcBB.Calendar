// Event reminders for signed-in members. Polls a small JSON endpoint once
// straight away and then every minute. It updates the navbar badge (events in
// the next 24 hours) and shows a toast for each reminder that's due, once per
// browser: the occurrences already shown are remembered in localStorage.
(function () {
    var toastEl = document.getElementById('calendarReminderToast');
    if (!toastEl) {
        return; // A guest, or the mod is disabled.
    }

    var POLL_INTERVAL_MS = 60000;
    var STORAGE_KEY = 'mvcbb-calendar-reminded';
    var MAX_REMEMBERED = 200;
    var url = toastEl.getAttribute('data-reminders-url');
    var queue = [];
    var showing = false;

    function remembered() {
        try {
            var stored = JSON.parse(window.localStorage.getItem(STORAGE_KEY) || '[]');
            return Array.isArray(stored) ? stored : [];
        } catch (e) {
            return [];
        }
    }

    function remember(key) {
        try {
            var keys = remembered().filter(function (k) { return k !== key; });
            keys.push(key);
            window.localStorage.setItem(STORAGE_KEY, JSON.stringify(keys.slice(-MAX_REMEMBERED)));
        } catch (e) {
            // Storage blocked: the reminder may show again on the next page, which is harmless.
        }
    }

    function updateBadge(count) {
        var badge = document.getElementById('calendarNextDayBadge');
        if (!badge) {
            return;
        }
        badge.textContent = count;
        badge.classList.toggle('d-none', count === 0);
    }

    function showNext() {
        if (showing || queue.length === 0 || !window.bootstrap) {
            return;
        }
        var reminder = queue.shift();
        showing = true;
        // textContent only: titles are member-written.
        document.getElementById('calendarReminderTitle').textContent = reminder.title;
        document.getElementById('calendarReminderWhen').textContent = reminder.when;
        document.getElementById('calendarReminderLink').setAttribute('href', reminder.url);
        remember(reminder.key);
        window.bootstrap.Toast.getOrCreateInstance(toastEl, { autohide: false }).show();
    }

    toastEl.addEventListener('hidden.bs.toast', function () {
        showing = false;
        showNext();
    });

    function poll() {
        fetch(url, { headers: { 'Accept': 'application/json' } })
            .then(function (response) { return response.ok ? response.json() : null; })
            .then(function (data) {
                if (!data || typeof data.nextDayCount !== 'number') {
                    return;
                }
                updateBadge(data.nextDayCount);
                var seen = remembered();
                (data.due || []).forEach(function (reminder) {
                    var queued = queue.some(function (q) { return q.key === reminder.key; });
                    if (seen.indexOf(reminder.key) === -1 && !queued) {
                        queue.push(reminder);
                    }
                });
                showNext();
            })
            .catch(function () {
                // Transient network/API hiccup - just skip this tick, next poll retries.
            });
    }

    if (url) {
        // Bootstrap's script loads after this one; give it a moment.
        window.setTimeout(poll, 1500);
        window.setInterval(poll, POLL_INTERVAL_MS);
    }
})();
