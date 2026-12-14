/**
 * SharannOS KDS & IRD Operational Client Engine
 * Lightweight, resilient 5-second polling loop with backoff, Web Audio API synthesis,
 * audio preferences, and double-action idempotency guards.
 */

(function () {
    'use strict';

    let pollTimer = null;
    let isPolling = false;
    let consecutiveErrors = 0;
    let lastKnownTicketIds = new Set();
    let isFirstLoad = true;
    let audioContext = null;
    let isAudioEnabled = localStorage.getItem('sh_kds_audio') !== 'false';
    let isDocumentVisible = !document.hidden;

    // Initialize on DOM Ready
    document.addEventListener('DOMContentLoaded', function () {
        initAudio();
        initPolling();
        initEventListeners();
    });

    // -------------------------------------------------------------------------
    // Web Audio API Synthesis (Subtle Restrained Chimes)
    // -------------------------------------------------------------------------
    function initAudio() {
        const audioToggleBtn = document.getElementById('btnKdsAudioToggle');
        if (audioToggleBtn) {
            updateAudioButtonUI(audioToggleBtn);
            audioToggleBtn.addEventListener('click', function () {
                isAudioEnabled = !isAudioEnabled;
                localStorage.setItem('sh_kds_audio', isAudioEnabled ? 'true' : 'false');
                updateAudioButtonUI(audioToggleBtn);
                if (isAudioEnabled) playOperationalChime('new_order');
            });
        }
    }

    function updateAudioButtonUI(btn) {
        if (isAudioEnabled) {
            btn.classList.remove('muted');
            btn.innerHTML = '<i class="fa fa-volume-up"></i> Sound: ON';
        } else {
            btn.classList.add('muted');
            btn.innerHTML = '<i class="fa fa-volume-off"></i> Sound: OFF';
        }
    }

    function playOperationalChime(type) {
        if (!isAudioEnabled) return;
        try {
            const AudioCtx = window.AudioContext || window.webkitAudioContext;
            if (!audioContext) audioContext = new AudioCtx();
            if (audioContext.state === 'suspended') audioContext.resume();

            const osc = audioContext.createOscillator();
            const gain = audioContext.createGain();
            osc.connect(gain);
            gain.connect(audioContext.destination);

            const now = audioContext.currentTime;

            if (type === 'new_order') {
                // Dual harmonic chime (523Hz C5 -> 659Hz E5)
                osc.type = 'sine';
                osc.frequency.setValueAtTime(523.25, now);
                osc.frequency.exponentialRampToValueAtTime(659.25, now + 0.2);
                gain.gain.setValueAtTime(0.2, now);
                gain.gain.exponentialRampToValueAtTime(0.001, now + 0.5);
                osc.start(now);
                osc.stop(now + 0.5);
            } else if (type === 'overdue') {
                // Low alert tone (330Hz E4 -> 293Hz D4)
                osc.type = 'triangle';
                osc.frequency.setValueAtTime(329.63, now);
                osc.frequency.setValueAtTime(293.66, now + 0.2);
                gain.gain.setValueAtTime(0.25, now);
                gain.gain.exponentialRampToValueAtTime(0.001, now + 0.6);
                osc.start(now);
                osc.stop(now + 0.6);
            }
        } catch (e) {
            // Audio context not allowed or unsupported
        }
    }

    // -------------------------------------------------------------------------
    // Resilient Polling Loop
    // -------------------------------------------------------------------------
    function initPolling() {
        document.addEventListener('visibilitychange', function () {
            isDocumentVisible = !document.hidden;
            if (isDocumentVisible) {
                // Resume polling immediately
                pollKdsFeed();
            }
        });

        // Start loop
        pollKdsFeed();
    }

    function pollKdsFeed() {
        if (isPolling) return;
        if (!isDocumentVisible) {
            scheduleNextPoll(10000); // Back off when tab hidden
            return;
        }

        isPolling = true;
        const station = document.getElementById('kdsStationFilter')?.value || 'All';
        const venue = document.getElementById('kdsVenueFilter')?.value || '';

        const url = `/FoodOrders/KdsFeed?station=${encodeURIComponent(station)}&venueId=${encodeURIComponent(venue)}`;

        fetch(url, { headers: { 'Accept': 'application/json' } })
            .then(res => {
                if (!res.ok) throw new Error('HTTP ' + res.status);
                return res.json();
            })
            .then(data => {
                consecutiveErrors = 0;
                hideConnectionBanner();
                updateKdsCounters(data);
                detectNewTickets(data.tickets);
                scheduleNextPoll(5000);
            })
            .catch(err => {
                consecutiveErrors++;
                showConnectionBanner();
                // Exponential backoff up to 20s
                const delay = Math.min(20000, 5000 * Math.pow(1.5, consecutiveErrors));
                scheduleNextPoll(delay);
            })
            .finally(() => {
                isPolling = false;
            });
    }

    function scheduleNextPoll(delayMs) {
        if (pollTimer) clearTimeout(pollTimer);
        pollTimer = setTimeout(pollKdsFeed, delayMs);
    }

    function detectNewTickets(tickets) {
        if (!tickets) return;
        const currentIds = new Set(tickets.map(t => t.orderId));

        if (!isFirstLoad) {
            let hasNew = false;
            for (let id of currentIds) {
                if (!lastKnownTicketIds.has(id)) {
                    hasNew = true;
                    break;
                }
            }
            if (hasNew) {
                playOperationalChime('new_order');
            }
        }

        lastKnownTicketIds = currentIds;
        isFirstLoad = false;
    }

    function updateKdsCounters(data) {
        const totalEl = document.getElementById('shKdsTotalOrders');
        const prepEl = document.getElementById('shKdsPrepOrders');
        const readyEl = document.getElementById('shKdsReadyOrders');
        const overdueEl = document.getElementById('shKdsOverdueOrders');

        if (totalEl) totalEl.textContent = data.totalActive;
        if (prepEl) prepEl.textContent = data.preparing;
        if (readyEl) readyEl.textContent = data.ready;
        if (overdueEl) overdueEl.textContent = data.overdue;
    }

    function showConnectionBanner() {
        const banner = document.getElementById('shKdsConnBanner');
        if (banner) {
            banner.className = 'sh-kds-conn-banner reconnecting';
            banner.textContent = 'Connection Disrupted — Reconnecting in background...';
            banner.style.display = 'block';
        }
    }

    function hideConnectionBanner() {
        const banner = document.getElementById('shKdsConnBanner');
        if (banner) {
            banner.style.display = 'none';
        }
    }

    // -------------------------------------------------------------------------
    // Event Listeners & UI Action Handlers
    // -------------------------------------------------------------------------
    function initEventListeners() {
        // Station filter tabs
        document.querySelectorAll('.sh-station-tab-btn').forEach(btn => {
            btn.addEventListener('click', function () {
                document.querySelectorAll('.sh-station-tab-btn').forEach(b => b.classList.remove('active'));
                this.classList.add('active');
                const station = this.getAttribute('data-station');
                const filterInput = document.getElementById('kdsStationFilter');
                if (filterInput) filterInput.value = station;
                filterTicketsLocally(station);
            });
        });

        // Search input
        const searchInput = document.getElementById('shKdsSearchInput');
        if (searchInput) {
            searchInput.addEventListener('input', function () {
                const term = this.value.toLowerCase().trim();
                document.querySelectorAll('.sh-ticket-card').forEach(card => {
                    const text = card.textContent.toLowerCase();
                    card.style.display = text.includes(term) ? '' : 'none';
                });
            });
        }

        // Delegate Item Status Action buttons
        document.addEventListener('click', function (e) {
            const btn = e.target.closest('.sh-item-btn');
            if (btn && !btn.disabled) {
                e.stopPropagation();
                handleItemStatusClick(btn);
            }

            // Ticket Master action buttons
            const masterBtn = e.target.closest('.sh-ticket-action-btn');
            if (masterBtn && !masterBtn.disabled) {
                e.stopPropagation();
                handleMasterOrderAction(masterBtn);
            }

            // Ticket Drawer click
            const card = e.target.closest('.sh-ticket-card');
            if (card && !e.target.closest('button')) {
                openTicketDrawer(card);
            }
        });

        // Close Drawer buttons
        const closeDrawerBtn = document.getElementById('shDrawerClose');
        const drawerBackdrop = document.getElementById('shKdsDrawerBackdrop');
        if (closeDrawerBtn) closeDrawerBtn.addEventListener('click', closeTicketDrawer);
        if (drawerBackdrop) drawerBackdrop.addEventListener('click', closeTicketDrawer);
    }

    function filterTicketsLocally(station) {
        document.querySelectorAll('.sh-ticket-card').forEach(card => {
            if (station === 'All') {
                card.style.display = '';
            } else {
                const cardStations = card.getAttribute('data-stations') || '';
                card.style.display = cardStations.toLowerCase().includes(station.toLowerCase()) ? '' : 'none';
            }
        });
    }

    // -------------------------------------------------------------------------
    // API Actions (with Idempotency & Loading Protection)
    // -------------------------------------------------------------------------
    function handleItemStatusClick(btn) {
        const itemId = btn.getAttribute('data-item-id');
        const targetStatus = btn.getAttribute('data-target-status');
        if (!itemId || !targetStatus) return;

        btn.disabled = true;
        btn.textContent = '...';

        fetch('/FoodOrders/UpdateItemStatus', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify({ itemId: parseInt(itemId), targetStatus: targetStatus })
        })
            .then(res => res.json())
            .then(data => {
                if (data.success) {
                    location.reload(); // Refresh ticket state
                } else {
                    alert(data.error || 'Failed to update item.');
                    btn.disabled = false;
                }
            })
            .catch(() => {
                alert('Network failure updating item.');
                btn.disabled = false;
            });
    }

    function handleMasterOrderAction(btn) {
        const orderId = btn.getAttribute('data-order-id');
        const targetStatus = btn.getAttribute('data-target-status');
        let runner = btn.getAttribute('data-runner') || '';

        if (targetStatus === 'OutForDelivery' && !runner) {
            runner = prompt('Enter assigned IRD Runner name / Staff ID:', 'Runner Staff') || '';
            if (!runner) return; // cancelled
        }

        btn.disabled = true;
        btn.textContent = 'Updating...';

        fetch('/FoodOrders/UpdateOrderStatus', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify({ orderId: parseInt(orderId), targetStatus: targetStatus, runnerName: runner })
        })
            .then(res => res.json())
            .then(data => {
                if (data.success) {
                    location.reload();
                } else {
                    alert(data.error || 'Failed to update order.');
                    btn.disabled = false;
                }
            })
            .catch(() => {
                alert('Network failure.');
                btn.disabled = false;
            });
    }

    function openTicketDrawer(card) {
        const drawer = document.getElementById('shKdsDrawer');
        const backdrop = document.getElementById('shKdsDrawerBackdrop');
        if (!drawer) return;

        const orderNum = card.querySelector('.sh-ticket-order-id')?.textContent || '';
        const room = card.querySelector('.sh-ticket-room')?.textContent || '';
        const timer = card.querySelector('.sh-ticket-timer')?.textContent || '';
        const guest = card.getAttribute('data-guest') || 'Guest';
        const venue = card.getAttribute('data-venue') || 'In-Room Dining';
        const notes = card.getAttribute('data-notes') || 'None';

        document.getElementById('drawerOrderTitle').textContent = `${orderNum} — ${room}`;
        document.getElementById('drawerMetaGuest').textContent = guest;
        document.getElementById('drawerMetaVenue').textContent = venue;
        document.getElementById('drawerMetaTimer').textContent = timer;
        document.getElementById('drawerMetaNotes').textContent = notes;

        drawer.classList.add('open');
        if (backdrop) backdrop.classList.add('open');
    }

    function closeTicketDrawer() {
        const drawer = document.getElementById('shKdsDrawer');
        const backdrop = document.getElementById('shKdsDrawerBackdrop');
        if (drawer) drawer.classList.remove('open');
        if (backdrop) backdrop.classList.remove('open');
    }

    // Expose print helper
    window.printKitchenTicket = function (orderId) {
        const win = window.open(`/FoodOrders/PrintTicket/${orderId}`, '_blank', 'width=380,height=600');
        if (win) {
            win.focus();
        }
    };

    // Expose tray action helper
    window.handleTrayAction = function (orderId, action) {
        fetch('/FoodOrders/UpdateTrayStatus', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify({ orderId: parseInt(orderId), action: action })
        })
            .then(res => res.json())
            .then(data => {
                if (data.success) {
                    location.reload();
                } else {
                    alert(data.error || 'Failed to update tray status.');
                }
            });
    };

    function getAntiForgeryToken() {
        return document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
    }

})();
