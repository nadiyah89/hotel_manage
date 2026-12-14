/**
 * SharannOS Luxury Application Shell & Sidebar Mechanics
 * Handles:
 * - Desktop collapsible sidebar state (persisted in localStorage)
 * - Mobile/Tablet off-canvas drawer with Escape and outside-click dismissal
 * - Safe global shortcut handler (Cmd/Ctrl + K) without hijacking input fields
 * - Live business clock display
 */

(function () {
  'use strict';

  document.addEventListener('DOMContentLoaded', () => {
    const shellContainer = document.getElementById('shShellContainer');
    const sidebar = document.getElementById('shSidebar');
    const backdrop = document.getElementById('shSidebarBackdrop');
    const toggleBtn = document.getElementById('shSidebarToggle');
    const mobileMoreBtn = document.getElementById('shMobileMoreBtn');
    const liveClockEl = document.getElementById('shLiveClock');

    // 1. Desktop Collapsed State Persistence
    const STORAGE_KEY = 'sharannos_sidebar_collapsed';
    const isCollapsed = localStorage.getItem(STORAGE_KEY) === 'true';

    if (window.innerWidth > 1024 && isCollapsed) {
      shellContainer?.classList.add('sh-shell-collapsed');
    }

    // Sidebar Scroll State & Active Item Visibility
    const sidebarNav = sidebar?.querySelector('.sh-sidebar-nav');
    const SCROLL_STORAGE_KEY = 'sharannos_sidebar_nav_scroll';
    const SCROLL_COLLAPSED_STORAGE_KEY = 'sharannos_sidebar_nav_scroll_collapsed';
    const LAST_NAV_STORAGE_KEY = 'sharannos_sidebar_last_nav';

    function getScrollStorageKey() {
      return shellContainer?.classList.contains('sh-shell-collapsed')
        ? SCROLL_COLLAPSED_STORAGE_KEY
        : SCROLL_STORAGE_KEY;
    }

    function readSavedScrollTop() {
      try {
        const savedPos = sessionStorage.getItem(getScrollStorageKey());
        if (savedPos === null) return null;
        const parsed = parseInt(savedPos, 10);
        return !isNaN(parsed) && parsed >= 0 ? parsed : null;
      } catch {
        return null;
      }
    }

    function saveSidebarScrollTop(force = false) {
      if (!sidebarNav) return;
      try {
        const top = sidebarNav.scrollTop;
        // Prevent wiping out a valid stored scroll position with 0 during DOM tear-down or unstyled layout
        if (!force && top === 0 && sidebarNav.scrollHeight <= sidebarNav.clientHeight) {
          return;
        }
        sessionStorage.setItem(getScrollStorageKey(), String(top));
      } catch {}
    }

    function restoreSidebarScrollTop() {
      if (!sidebarNav) return false;
      const savedTop = readSavedScrollTop();
      if (savedTop === null) return false;
      const maxTop = Math.max(0, sidebarNav.scrollHeight - sidebarNav.clientHeight);
      sidebarNav.scrollTop = Math.min(savedTop, maxTop);
      return true;
    }

    function openActiveNavGroup() {
      if (!sidebarNav) return;
      const activeItem = sidebarNav.querySelector('.sh-nav-item.active');
      if (!activeItem) return;
      const collapsedParent = activeItem.closest('.collapse:not(.show), .nav-2-level:not(.show):not(.in):not(.mm-show)');
      if (collapsedParent) {
        collapsedParent.classList.add('show', 'in', 'mm-show');
        collapsedParent.style.height = '';
      }
    }

    function ensureActiveSidebarItemVisible(isSmooth = false) {
      if (!sidebarNav) return;
      const activeItem = sidebarNav.querySelector('.sh-nav-item.active');
      if (!activeItem) return;

      const navRect = sidebarNav.getBoundingClientRect();
      const itemRect = activeItem.getBoundingClientRect();

      // Guard against layout unmounted or hidden elements
      if (navRect.height === 0 || itemRect.height === 0) return;

      const padding = 16;
      const isAbove = itemRect.top < (navRect.top + padding);
      const isBelow = itemRect.bottom > (navRect.bottom - padding);

      if (isAbove) {
        const delta = itemRect.top - navRect.top - padding;
        if (isSmooth) {
          sidebarNav.scrollBy({ top: delta, behavior: 'smooth' });
        } else {
          sidebarNav.scrollTop += delta;
        }
      } else if (isBelow) {
        const delta = itemRect.bottom - navRect.bottom + padding;
        if (isSmooth) {
          sidebarNav.scrollBy({ top: delta, behavior: 'smooth' });
        } else {
          sidebarNav.scrollTop += delta;
        }
      }
    }

    if (sidebarNav) {
      openActiveNavGroup();
      restoreSidebarScrollTop();

      // Ensure stable layout after fonts & styles load
      const settleScroll = () => {
        restoreSidebarScrollTop();
        ensureActiveSidebarItemVisible(false);
      };

      requestAnimationFrame(() => {
        settleScroll();
        setTimeout(settleScroll, 50);
        setTimeout(settleScroll, 150);
      });

      if (document.fonts && document.fonts.ready) {
        document.fonts.ready.then(settleScroll).catch(() => {});
      }

      // Track scroll changes passively
      let scrollRaf = null;
      sidebarNav.addEventListener('scroll', () => {
        if (scrollRaf) return;
        scrollRaf = requestAnimationFrame(() => {
          scrollRaf = null;
          saveSidebarScrollTop();
        });
      }, { passive: true });

      // Save scroll position immediately before navigation starts
      sidebarNav.addEventListener('pointerdown', (e) => {
        const link = e.target.closest('a.sh-nav-item');
        if (!link) return;
        saveSidebarScrollTop(true);
        try {
          sessionStorage.setItem(LAST_NAV_STORAGE_KEY, JSON.stringify({
            href: link.href,
            text: (link.textContent || '').replace(/\s+/g, ' ').trim(),
            scrollTop: sidebarNav.scrollTop
          }));
        } catch {}
      }, { passive: true });

      sidebarNav.addEventListener('click', (e) => {
        if (e.target.closest('a.sh-nav-item')) {
          saveSidebarScrollTop(true);
        }
      });

      window.addEventListener('pagehide', () => saveSidebarScrollTop(false));
      window.addEventListener('beforeunload', () => saveSidebarScrollTop(false));
      window.addEventListener('pageshow', () => {
        restoreSidebarScrollTop();
        ensureActiveSidebarItemVisible(false);
      });
    }

    // Toggle Handler
    toggleBtn?.addEventListener('click', () => {
      if (window.matchMedia('(max-width: 1024px)').matches) {
        // Mobile / Tablet Drawer
        const isOpen = sidebar?.classList.contains('sh-drawer-open');
        if (isOpen) {
          closeDrawer();
        } else {
          openDrawer();
        }
      } else {
        // Desktop Collapse
        shellContainer?.classList.toggle('sh-shell-collapsed');
        const nowCollapsed = shellContainer?.classList.contains('sh-shell-collapsed');
        localStorage.setItem(STORAGE_KEY, nowCollapsed ? 'true' : 'false');
        restoreSidebarScrollTop();
        setTimeout(() => {
          restoreSidebarScrollTop();
          ensureActiveSidebarItemVisible(false);
        }, 280);
      }
    });

    function openDrawer() {
      sidebar?.classList.add('sh-drawer-open');
      backdrop?.classList.add('sh-drawer-open');
      document.body.style.overflow = 'hidden';
      restoreSidebarScrollTop();
      ensureActiveSidebarItemVisible(false);
      // Focus active link or first link in drawer
      const activeLink = sidebar?.querySelector('a.sh-nav-item.active') || sidebar?.querySelector('a.sh-nav-item');
      activeLink?.focus();
    }

    function closeDrawer() {
      sidebar?.classList.remove('sh-drawer-open');
      backdrop?.classList.remove('sh-drawer-open');
      document.body.style.overflow = '';
      toggleBtn?.focus();
    }

    // Outside Click Close
    backdrop?.addEventListener('click', closeDrawer);
    mobileMoreBtn?.addEventListener('click', () => {
      if (sidebar?.classList.contains('sh-drawer-open')) {
        closeDrawer();
      } else {
        openDrawer();
      }
    });

    // Escape Key Handler
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        if (sidebar?.classList.contains('sh-drawer-open')) {
          closeDrawer();
        }
      }
    });

    // 2. Safe Omni-Search Keyboard Shortcut (Cmd+K / Ctrl+K)
    document.addEventListener('keydown', (e) => {
      if ((e.metaKey || e.ctrlKey) && (e.key === 'k' || e.key === 'K')) {
        const activeTag = document.activeElement ? document.activeElement.tagName.toLowerCase() : '';
        const isEditable = document.activeElement ? document.activeElement.isContentEditable : false;

        // Never hijack when user is typing inside form elements
        if (activeTag === 'input' || activeTag === 'textarea' || activeTag === 'select' || isEditable) {
          return;
        }

        e.preventDefault();
        const searchBtn = document.getElementById('shOmniSearchBtn');
        if (searchBtn) {
          searchBtn.click();
        }
      }
    });

    // 3. Live Business Clock & Time-Aware Greetings
    function getTimeContext(dateObj) {
      const h = dateObj.getHours();
      let salutation = "Good night";
      let status = "Night audit preparation is approaching.";

      if (h >= 5 && h < 12) {
        salutation = "Good morning";
        status = "Ready for today's arrivals.";
      } else if (h >= 12 && h < 17) {
        salutation = "Good afternoon";
        status = "Everything is running smoothly.";
      } else if (h >= 17 && h < 21) {
        salutation = "Good evening";
        status = "Evening operations are underway.";
      }
      return { salutation, status };
    }

    function updateClock() {
      const now = new Date();
      if (liveClockEl) {
        const hours = String(now.getHours()).padStart(2, '0');
        const minutes = String(now.getMinutes()).padStart(2, '0');
        const seconds = String(now.getSeconds()).padStart(2, '0');
        liveClockEl.textContent = `${hours}:${minutes}:${seconds}`;
      }

      // Update greeting text elements dynamically if present
      const salutationEl = document.getElementById('shGreetingSalutation');
      const popoverSalutationEl = document.getElementById('shPopoverGreeting');
      const popoverStatusEl = document.getElementById('shPopoverStatusText');

      const ctx = getTimeContext(now);
      if (salutationEl) salutationEl.textContent = `${ctx.salutation},`;
      if (popoverSalutationEl) popoverSalutationEl.textContent = ctx.salutation;
      if (popoverStatusEl) popoverStatusEl.textContent = ctx.status;
    }

    if (liveClockEl) {
      updateClock();
      setInterval(updateClock, 1000);
    }

    // 4. Compact User Greeting & Profile Popover Interactions
    const greetingBtn = document.getElementById('shUserGreetingBtn');
    const popover = document.getElementById('shProfilePopover');

    function openPopover() {
      if (!popover || !greetingBtn) return;
      popover.style.display = 'block';
      // Trigger reflow for transition
      void popover.offsetWidth;
      popover.classList.add('is-visible');
      greetingBtn.classList.add('is-open');
      greetingBtn.setAttribute('aria-expanded', 'true');
    }

    function closePopover() {
      if (!popover || !greetingBtn) return;
      popover.classList.remove('is-visible');
      greetingBtn.classList.remove('is-open');
      greetingBtn.setAttribute('aria-expanded', 'false');
      setTimeout(() => {
        if (!popover.classList.contains('is-visible')) {
          popover.style.display = 'none';
        }
      }, 180);
    }

    function togglePopover() {
      if (!popover) return;
      if (popover.classList.contains('is-visible')) {
        closePopover();
      } else {
        openPopover();
      }
    }

    greetingBtn?.addEventListener('click', (e) => {
      e.stopPropagation();
      togglePopover();
    });

    // Close when clicking outside
    document.addEventListener('click', (e) => {
      if (popover && popover.classList.contains('is-visible')) {
        if (!popover.contains(e.target) && !greetingBtn.contains(e.target)) {
          closePopover();
        }
      }
    });

    // Close on Escape key and return focus
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        if (popover && popover.classList.contains('is-visible')) {
          closePopover();
          greetingBtn?.focus();
        }
      }
    });

    // 5. Authoritative Global Omni-Search Modal (Sitewide)
    function initGlobalOmniSearch() {
      const searchTrigger = document.getElementById('shOmniSearchBtn');
      const searchBackdrop = document.getElementById('shSearchModalBackdrop');
      const searchInput = document.getElementById('shSearchInput');
      const searchResultsList = document.getElementById('shSearchResultsList');
      const btnCloseSearch = document.getElementById('btnCloseSearchModal');

      if (!searchTrigger || !searchBackdrop) return;

      function escapeHtml(value) {
        return String(value ?? '')
          .replace(/&/g, '&amp;')
          .replace(/</g, '&lt;')
          .replace(/>/g, '&gt;')
          .replace(/"/g, '&quot;')
          .replace(/'/g, '&#39;');
      }

      function openSearchModal() {
        searchBackdrop.classList.add('open');
        document.body.style.overflow = 'hidden';
        if (searchInput) {
          searchInput.value = '';
          setTimeout(() => searchInput.focus(), 50);
        }
        if (searchResultsList) {
          searchResultsList.innerHTML = `
            <div class="p-4 text-center text-muted font-13" id="shSearchEmptyPrompt">
              <i class="fa fa-keyboard-o font-18 d-block mb-1"></i>
              Type at least 2 characters to search across live hotel operations...
            </div>
          `;
        }
      }

      function closeSearchModal() {
        searchBackdrop.classList.remove('open');
        document.body.style.overflow = '';
        searchTrigger.focus();
      }

      searchTrigger.addEventListener('click', (e) => {
        e.preventDefault();
        openSearchModal();
      });

      if (btnCloseSearch) {
        btnCloseSearch.addEventListener('click', closeSearchModal);
      }

      searchBackdrop.addEventListener('click', (e) => {
        if (e.target === searchBackdrop) closeSearchModal();
      });

      document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && searchBackdrop.classList.contains('open')) {
          closeSearchModal();
        }
      });

      let searchDebounceTimer;
      if (searchInput) {
        searchInput.addEventListener('input', (e) => {
          clearTimeout(searchDebounceTimer);
          const val = e.target.value.trim();

          if (val.length < 2) {
            if (searchResultsList) {
              searchResultsList.innerHTML = `
                <div class="p-4 text-center text-muted font-13">
                  Type at least 2 characters to search across live hotel operations...
                </div>
              `;
            }
            return;
          }

          searchDebounceTimer = setTimeout(async () => {
            if (searchResultsList) {
              searchResultsList.innerHTML = `
                <div class="p-4 text-center text-muted font-13">
                  <i class="fa fa-circle-o-notch fa-spin mb-1"></i> Searching operations...
                </div>
              `;
            }

            try {
              const res = await fetch(`/Dashboard/OmniSearch?q=${encodeURIComponent(val)}`);
              if (!res.ok) throw new Error('Search failed');
              const items = await res.json();

              if (!items || items.length === 0) {
                searchResultsList.innerHTML = `
                  <div class="p-4 text-center text-muted font-13">
                    No matching records found for "<strong>${escapeHtml(val)}</strong>".
                  </div>
                `;
                return;
              }

              let html = '';
              items.forEach((item) => {
                const route = item.route || '#';
                const title = escapeHtml(item.title);
                const subtitle = escapeHtml(item.subtitle);
                const badge = escapeHtml(item.badgeText || item.category);
                html += `
                  <a href="${escapeHtml(route)}" class="sh-search-result-item">
                    <div>
                      <strong class="text-dark">${title}</strong>
                      <div class="font-12 text-muted">${subtitle}</div>
                    </div>
                    <span class="badge badge-light border text-secondary font-11">${badge}</span>
                  </a>
                `;
              });
              searchResultsList.innerHTML = html;
            } catch {
              searchResultsList.innerHTML = `
                <div class="p-4 text-center text-danger font-13">
                  Search query encountered an error. Please retry.
                </div>
              `;
            }
          }, 250);
        });
      }
    }

    // Universal Bootstrap 4/5 Modal Bridge (gracefully handles BS5 attributes on BS4 runtime without double-firing)
    document.addEventListener('click', (e) => {
      const toggle = e.target.closest('[data-bs-toggle="modal"]');
      // Only handle triggers that have data-bs-toggle (BS5) and NOT data-toggle (BS4 handles data-toggle natively)
      if (toggle && !toggle.hasAttribute('data-toggle')) {
        const targetId = toggle.getAttribute('data-bs-target') || toggle.getAttribute('href');
        if (targetId && targetId.startsWith('#')) {
          const modalEl = document.querySelector(targetId);
          if (modalEl) {
            e.preventDefault();
            if (window.$ && typeof window.$(modalEl).modal === 'function') {
              window.$(modalEl).modal('show');
            } else {
              modalEl.classList.add('show');
              modalEl.style.display = 'block';
              document.body.classList.add('modal-open');
            }
          }
        }
      }

      const dismiss = e.target.closest('[data-bs-dismiss="modal"]');
      if (dismiss && !dismiss.hasAttribute('data-dismiss')) {
        const modalEl = dismiss.closest('.modal');
        if (modalEl) {
          e.preventDefault();
          if (window.$ && typeof window.$(modalEl).modal === 'function') {
            window.$(modalEl).modal('hide');
          } else {
            modalEl.classList.remove('show');
            modalEl.style.display = 'none';
            document.body.classList.remove('modal-open');
            const bd = document.querySelector('.modal-backdrop');
            if (bd) bd.remove();
          }
        }
      }
    });

    initGlobalOmniSearch();
  });
})();
