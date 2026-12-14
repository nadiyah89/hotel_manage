/**
 * SharannOS Living Hotel Command Center Client Controller
 * Handles:
 * - Instant Mode Switcher (Immersive Floor View vs. Quick Operations)
 * - Safe Keyboard Navigation (Q, N, O, H, Cmd+K, Escape) with input-protection
 * - Room Inspection Flyout fetch, render, and accessibility focus trapping
 * - Secure Omni-Search debounced queries and result navigation
 */

(function () {
  'use strict';

  document.addEventListener('DOMContentLoaded', () => {
    const floorPlanView = document.getElementById('floorPlanView');
    const timelineView = document.getElementById('timelineView');
    const opsFeedsView = document.getElementById('opsFeedsView');
    const quickOpsViewWrapper = document.getElementById('quickOpsViewWrapper');
    const immersiveView = document.getElementById('immersiveView');
    const quickOpsView = document.getElementById('quickOpsView');

    const btnModeImmersive = document.getElementById('btnModeImmersive');
    const btnModeTimeline = document.getElementById('btnModeTimeline');
    const btnModeOps = document.getElementById('btnModeOps');
    const btnModeQuickOps = document.getElementById('btnModeQuickOps');

    const flyoutBackdrop = document.getElementById('shRoomFlyoutBackdrop');
    const flyoutDrawer = document.getElementById('shRoomFlyoutDrawer');
    const flyoutContent = document.getElementById('shRoomFlyoutContent');
    const searchBackdrop = document.getElementById('shSearchModalBackdrop');

    let activeTriggerElement = null;

    // =========================================================================
    // 1. INSTANT MODE SWITCHING (Zero Reload)
    // =========================================================================
    function setMode(mode) {
      // Hide all operational view sections
      if (floorPlanView) floorPlanView.style.display = 'none';
      if (timelineView) timelineView.style.display = 'none';
      if (opsFeedsView) opsFeedsView.style.display = 'none';
      if (quickOpsViewWrapper) quickOpsViewWrapper.style.display = 'none';

      // Clear active states
      btnModeImmersive?.classList.remove('active');
      btnModeTimeline?.classList.remove('active');
      btnModeOps?.classList.remove('active');
      btnModeQuickOps?.classList.remove('active');

      if (mode === 'timeline') {
        if (timelineView) timelineView.style.display = 'block';
        btnModeTimeline?.classList.add('active');
        history.replaceState(null, '', '?mode=timeline');
      } else if (mode === 'ops') {
        if (opsFeedsView) opsFeedsView.style.display = 'block';
        btnModeOps?.classList.add('active');
        history.replaceState(null, '', '?mode=ops');
      } else if (mode === 'quickops') {
        if (quickOpsViewWrapper) quickOpsViewWrapper.style.display = 'block';
        if (quickOpsView) quickOpsView.style.display = 'flex';
        btnModeQuickOps?.classList.add('active');
        history.replaceState(null, '', '?mode=quickops');
      } else {
        if (floorPlanView) floorPlanView.style.display = 'block';
        if (immersiveView) immersiveView.style.display = 'flex';
        btnModeImmersive?.classList.add('active');
        history.replaceState(null, '', '?mode=immersive');
      }
    }

    btnModeImmersive?.addEventListener('click', (e) => {
      e.preventDefault();
      setMode('immersive');
    });

    btnModeTimeline?.addEventListener('click', (e) => {
      e.preventDefault();
      setMode('timeline');
    });

    btnModeOps?.addEventListener('click', (e) => {
      e.preventDefault();
      setMode('ops');
    });

    btnModeQuickOps?.addEventListener('click', (e) => {
      e.preventDefault();
      setMode('quickops');
    });

    // =========================================================================
    // 2. ROOM INSPECTION FLYOUT
    // =========================================================================
    async function openRoomFlyout(roomId, triggerEl) {
      activeTriggerElement = triggerEl || document.activeElement;
      if (!flyoutDrawer || !flyoutBackdrop) return;

      flyoutDrawer.classList.add('open');
      flyoutBackdrop.classList.add('open');
      document.body.style.overflow = 'hidden';

      if (flyoutContent) {
        flyoutContent.innerHTML = `
          <div class="p-5 text-center text-muted font-13">
            <i class="fa fa-circle-o-notch fa-spin fa-2x mb-3 text-secondary"></i>
            <div>Loading room architecture &amp; operational state...</div>
          </div>
        `;
      }

      try {
        const res = await fetch(`/Dashboard/RoomInspection?roomId=${encodeURIComponent(roomId)}`);
        if (!res.ok) {
          throw new Error(res.status === 404 ? 'Room record no longer exists.' : 'Failed to load room data.');
        }
        const html = await res.text();
        if (flyoutContent) {
          flyoutContent.innerHTML = html;
          // Wire up flyout close button
          document.getElementById('btnCloseRoomFlyout')?.addEventListener('click', closeRoomFlyout);
          initRoomGallery(flyoutContent);
          // Focus first interactive element in flyout
          const firstAction = flyoutContent.querySelector('button, a');
          firstAction?.focus();
        }
      } catch (err) {
        console.error('Room inspection failed', { roomId, error: err });
        if (flyoutContent) {
          flyoutContent.innerHTML = `
            <div class="sh-flyout-error-state">
              <i class="fa fa-exclamation-triangle fa-2x mb-2" aria-hidden="true"></i>
              <div class="font-weight-bold">${err.message || 'Unable to inspect room details.'}</div>
              <p>Please retry, or close the drawer and refresh the room board if the room was recently changed.</p>
              <div class="sh-flyout-error-actions">
                <button type="button" class="sh-btn-primary" id="btnRetryRoomFlyout">Retry</button>
                <button type="button" class="sh-btn-secondary" id="btnCloseErroredRoomFlyout">Close</button>
              </div>
            </div>
          `;
          document.getElementById('btnRetryRoomFlyout')?.addEventListener('click', () => openRoomFlyout(roomId, triggerEl));
          document.getElementById('btnCloseErroredRoomFlyout')?.addEventListener('click', closeRoomFlyout);
        }
      }
    }

    function initRoomGallery(scope) {
      const gallery = scope.querySelector('[data-room-gallery]');
      if (!gallery) return;

      const mainImage = gallery.querySelector('[data-gallery-main]');
      const thumbs = Array.from(gallery.querySelectorAll('[data-gallery-thumb]'));
      const prevBtn = gallery.querySelector('[data-gallery-prev]');
      const nextBtn = gallery.querySelector('[data-gallery-next]');
      let currentIndex = 0;

      function showImage(index) {
        if (!mainImage || thumbs.length === 0) return;
        currentIndex = (index + thumbs.length) % thumbs.length;
        const nextSrc = thumbs[currentIndex].getAttribute('data-gallery-src');
        if (!nextSrc) return;
        mainImage.src = nextSrc;
        thumbs.forEach((thumb, i) => {
          thumb.classList.toggle('active', i === currentIndex);
          thumb.setAttribute('aria-pressed', i === currentIndex ? 'true' : 'false');
        });
      }

      thumbs.forEach((thumb, index) => {
        thumb.addEventListener('click', () => showImage(index));
      });
      prevBtn?.addEventListener('click', () => showImage(currentIndex - 1));
      nextBtn?.addEventListener('click', () => showImage(currentIndex + 1));
    }

    function closeRoomFlyout() {
      flyoutDrawer?.classList.remove('open');
      flyoutBackdrop?.classList.remove('open');
      document.body.style.overflow = '';
      if (activeTriggerElement && typeof activeTriggerElement.focus === 'function') {
        activeTriggerElement.focus();
      }
    }

    flyoutBackdrop?.addEventListener('click', closeRoomFlyout);

    // Attach click and keyboard listeners to room pods
    document.querySelectorAll('.sh-room-pod').forEach((pod) => {
      const roomId = pod.getAttribute('data-room-id');
      if (!roomId) return;

      pod.addEventListener('click', () => openRoomFlyout(roomId, pod));
      pod.addEventListener('keydown', (e) => {
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          openRoomFlyout(roomId, pod);
        }
      });
    });

    // =========================================================================
    // =========================================================================
    // 3. SAFE GLOBAL KEYBOARD SHORTCUTS
    // =========================================================================
    document.addEventListener('keydown', (e) => {
      // 1. Escape closes topmost room flyout
      if (e.key === 'Escape') {
        if (flyoutDrawer?.classList.contains('open')) {
          closeRoomFlyout();
          return;
        }
      }

      // Check if user is typing in form controls
      const activeTag = document.activeElement ? document.activeElement.tagName.toLowerCase() : '';
      const isContentEditable = document.activeElement ? document.activeElement.isContentEditable : false;

      if (activeTag === 'input' || activeTag === 'textarea' || activeTag === 'select' || isContentEditable) {
        return; // NEVER hijack input typing
      }

      // If search modal is open, ignore operational hotkeys
      if (searchBackdrop?.classList.contains('open')) return;

      // Operational Hotkeys
      switch (e.key.toLowerCase()) {
        case 'q':
          e.preventDefault();
          const currentMode = quickOpsView?.style.display === 'flex' ? 'quickops' : 'immersive';
          setMode(currentMode === 'immersive' ? 'quickops' : 'immersive');
          break;
        case 'n':
          // Fast Check In
          e.preventDefault();
          window.location.href = '/RoomService/CheckIn';
          break;
        case 'o':
          // Food Orders
          e.preventDefault();
          window.location.href = '/FoodOrders/Index';
          break;
        case 'h':
          // Housekeeping filter
          e.preventDefault();
          window.location.href = '/Dashboard?mode=quickops&dept=housekeeping';
          break;
      }
    });
  });
})();
