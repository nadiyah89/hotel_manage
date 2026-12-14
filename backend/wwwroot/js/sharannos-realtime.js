/**
 * SharannOS Real-Time Operations Client (SignalR + Live Department Sync)
 * Responsible for connection lifecycle, toast dispatches, bell updates, and DOM events.
 */
(function () {
    "use strict";

    if (!window.signalR) {
        console.warn("[SharannOS RealTime] SignalR library not loaded. Real-time updates offline.");
        return;
    }

    const hubUrl = "/hubs/hotel-operations";
    let connection = null;
    let isConnecting = false;

    function buildConnection() {
        return new signalR.HubConnectionBuilder()
            .withUrl(hubUrl)
            .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
            .configureLogging(signalR.LogLevel.Warning)
            .build();
    }

    function init() {
        connection = buildConnection();

        connection.on("ReceiveHotelEvent", function (evt) {
            handleRealtimeEvent(evt);
        });

        connection.onreconnected(function (connectionId) {
            console.log("[SharannOS RealTime] Reconnected with ID: " + connectionId);
            connection.invoke("RefreshGroups").catch(function (err) {
                console.error("[SharannOS RealTime] Error refreshing groups on reconnect:", err);
            });
            fetchUnreadCount();
        });

        connection.onclose(function (error) {
            if (error) {
                console.warn("[SharannOS RealTime] Connection closed with error:", error);
            }
        });

        startConnection();
        setupNotificationBell();
        fetchUnreadCount();
    }

    function startConnection() {
        if (isConnecting || (connection && connection.state === signalR.HubConnectionState.Connected)) {
            return;
        }
        isConnecting = true;
        connection.start()
            .then(function () {
                isConnecting = false;
                console.log("[SharannOS RealTime] Connected to Hotel Operations Hub.");
            })
            .catch(function (err) {
                isConnecting = false;
                console.warn("[SharannOS RealTime] Initial connection failed:", err.toString());
            });
    }

    const seenEventIds = new Set();
    const maxSeenEvents = 100;

    function handleRealtimeEvent(evt) {
        if (!evt) return;

        // Idempotency: Prevent duplicate toast storms if the same EventId is delivered multiple times
        if (evt.eventId) {
            if (seenEventIds.has(evt.eventId)) {
                return;
            }
            seenEventIds.add(evt.eventId);
            if (seenEventIds.size > maxSeenEvents) {
                const oldest = seenEventIds.values().next().value;
                seenEventIds.delete(oldest);
            }
        }

        // 1. Show compact non-blocking toast
        showOperationalToast(evt);

        // 2. Update Bell Unread Count
        fetchUnreadCount();

        // 3. Dispatch DOM Custom Events for live page targeting
        const eventDetail = { detail: evt };
        document.dispatchEvent(new CustomEvent("sharannos:hotel-event", eventDetail));
        document.dispatchEvent(new CustomEvent("sharannos:notification", eventDetail));

        if (evt.eventType) {
            document.dispatchEvent(new CustomEvent("sharannos:" + evt.eventType.toLowerCase(), eventDetail));
        }

        // Targeted convenience events
        if (evt.eventType === "RoomReady" || evt.eventType === "RoomCleaningChanged") {
            document.dispatchEvent(new CustomEvent("sharannos:room-ready", eventDetail));
        }
        if (evt.eventType === "FoodOrderReady") {
            document.dispatchEvent(new CustomEvent("sharannos:food-ready", eventDetail));
        }
        if (evt.eventType === "OperationalAttention") {
            document.dispatchEvent(new CustomEvent("sharannos:attention-changed", eventDetail));
        }
    }

    function showOperationalToast(evt) {
        if (typeof toastr === "undefined") return;

        const title = evt.title || "Operations Update";
        const message = evt.message || "";
        const severity = (evt.severity || "info").toLowerCase();

        toastr.options = toastr.options || {};
        toastr.options.closeButton = true;
        toastr.options.progressBar = true;
        toastr.options.timeOut = severity === "critical" ? 10000 : 5000;
        toastr.options.extendedTimeOut = 3000;

        if (severity === "critical") {
            toastr.error(message, title);
        } else if (severity === "warning") {
            toastr.warning(message, title);
        } else if (severity === "success") {
            toastr.success(message, title);
        } else {
            toastr.info(message, title);
        }
    }

    function fetchUnreadCount() {
        fetch("/Notifications/UnreadCount", {
            headers: { "X-Requested-With": "XMLHttpRequest" }
        })
        .then(function (res) {
            if (!res.ok) throw new Error("Status " + res.status);
            return res.json();
        })
        .then(function (data) {
            updateBadgeUI(data.unreadCount || 0);
        })
        .catch(function () {
            // Suppress offline/background failure
        });
    }

    function updateBadgeUI(count) {
        const badge = document.getElementById("shNotificationBadge");
        if (!badge) return;

        if (count > 0) {
            badge.textContent = count > 99 ? "99+" : count;
            badge.style.display = "inline-flex";
        } else {
            badge.textContent = "0";
            badge.style.display = "none";
        }
    }

    function setupNotificationBell() {
        const bellBtn = document.getElementById("shNotificationBtn");
        const popover = document.getElementById("shNotificationPopover");

        if (!bellBtn || !popover) return;

        bellBtn.addEventListener("click", function (e) {
            e.preventDefault();
            e.stopPropagation();

            const isShown = popover.style.display === "block";
            if (isShown) {
                popover.style.display = "none";
            } else {
                popover.style.display = "block";
                loadRecentNotifications();
            }
        });

        document.addEventListener("click", function (e) {
            if (!popover.contains(e.target) && e.target !== bellBtn && !bellBtn.contains(e.target)) {
                popover.style.display = "none";
            }
        });
    }

    function loadRecentNotifications() {
        const listContainer = document.getElementById("shNotificationList");
        if (!listContainer) return;

        listContainer.innerHTML = '<div style="padding:16px;text-align:center;color:#998b7f;font-size:0.8rem;"><i class="fa fa-spinner fa-spin"></i> Loading alerts...</div>';

        fetch("/Notifications/Recent", {
            headers: { "X-Requested-With": "XMLHttpRequest" }
        })
        .then(function (res) { return res.json(); })
        .then(function (data) {
            renderRecentItems(data.items || []);
        })
        .catch(function () {
            listContainer.innerHTML = '<div style="padding:16px;text-align:center;color:#b91c1c;font-size:0.8rem;">Unable to load alerts.</div>';
        });
    }

    function renderRecentItems(items) {
        const listContainer = document.getElementById("shNotificationList");
        if (!listContainer) return;

        if (items.length === 0) {
            listContainer.innerHTML = '<div style="padding:20px;text-align:center;color:#998b7f;font-size:0.8rem;">No recent notifications</div>';
            return;
        }

        let html = "";
        items.forEach(function (item) {
            const sevColor = item.severity === "Critical" ? "#dc2626" :
                             (item.severity === "Warning" ? "#d97706" :
                             (item.severity === "Success" ? "#16a34a" : "#2563eb"));

            html += `
                <div class="sh-popover-notif-item ${item.isRead ? 'read' : 'unread'}" data-id="${item.id}" data-url="${escapeHtml(item.actionUrl || '')}"
                     style="padding:10px 14px;border-bottom:1px solid #f0ebe4;display:flex;gap:10px;align-items:flex-start;background:${item.isRead ? '#ffffff' : '#fdfaf6'};cursor:pointer;">
                    <div style="width:8px;height:8px;border-radius:50%;background:${sevColor};margin-top:5px;flex-shrink:0;"></div>
                    <div style="flex:1;min-width:0;">
                        <div style="display:flex;justify-content:space-between;align-items:baseline;gap:6px;">
                            <span style="font-size:0.82rem;font-weight:600;color:#2c241e;overflow:visible;overflow-wrap:anywhere;white-space:normal;">${escapeHtml(item.title)}</span>
                            <span style="font-size:0.68rem;color:#9e9083;flex-shrink:0;">${item.timeAgo}</span>
                        </div>
                        <p style="margin:2px 0 0 0;font-size:0.75rem;color:#6b5d52;line-height:1.3;display:block;overflow-wrap:anywhere;overflow:visible;">
                            ${escapeHtml(item.message)}
                        </p>
                    </div>
                </div>
            `;
        });

        listContainer.innerHTML = html;

        // Attach click handlers to mark read and optionally navigate
        listContainer.querySelectorAll(".sh-popover-notif-item").forEach(function (el) {
            el.addEventListener("click", function () {
                const id = this.getAttribute("data-id");
                const targetUrl = this.getAttribute("data-url");
                markNotificationRead(id, this);
                if (targetUrl && targetUrl.trim() !== "") {
                    window.location.href = targetUrl;
                }
            });
        });
    }

    function markNotificationRead(id, element) {
        const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || "";

        fetch("/Notifications/MarkRead?id=" + id, {
            method: "POST",
            headers: {
                "RequestVerificationToken": token,
                "X-Requested-With": "XMLHttpRequest"
            }
        })
        .then(function (res) { return res.json(); })
        .then(function (data) {
            if (data.success && element) {
                element.style.background = "#ffffff";
                element.classList.remove("unread");
                element.classList.add("read");
                fetchUnreadCount();
            }
        })
        .catch(console.error);
    }

    function escapeHtml(str) {
        if (!str) return "";
        return str.replace(/[&<>'"]/g, function (tag) {
            return {
                "&": "&amp;",
                "<": "&lt;",
                ">": "&gt;",
                "'": "&#39;",
                '"': "&quot;"
            }[tag] || tag;
        });
    }

    // Public API
    window.SharannOSRealtime = {
        init: init,
        connection: function () { return connection; },
        refreshGroups: function () {
            if (connection && connection.state === signalR.HubConnectionState.Connected) {
                return connection.invoke("RefreshGroups");
            }
            return Promise.resolve();
        },
        fetchUnreadCount: fetchUnreadCount
    };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", init);
    } else {
        init();
    }
})();
