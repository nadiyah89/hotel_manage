(function () {
  'use strict';

  const path = window.location.pathname || '/';
  const pwaEnabledPaths = ['/GuestPortal', '/Palace'];
  const shouldEnablePwa = pwaEnabledPaths.some(prefix => path === prefix || path.startsWith(`${prefix}/`));
  const cachePrefixes = ['sharannos-static-'];

  const root = document.documentElement;
  const banner = document.createElement('div');
  banner.className = 'sh-offline-banner';
  banner.setAttribute('role', 'status');
  banner.setAttribute('aria-live', 'polite');
  banner.innerHTML = '<strong>Connection unavailable</strong><span>Live hotel operations will resume when the network returns.</span>';

  function ensureBanner() {
    if (!document.body.contains(banner)) {
      document.body.appendChild(banner);
    }
  }

  function setNetworkState() {
    const offline = !navigator.onLine;
    root.classList.toggle('sh-is-offline', offline);
    ensureBanner();
    banner.hidden = !offline;
  }

  window.addEventListener('online', setNetworkState);
  window.addEventListener('offline', setNetworkState);
  document.addEventListener('DOMContentLoaded', setNetworkState);

  async function clearSharannOsCaches() {
    if (!('caches' in window)) return;

    const keys = await caches.keys();
    await Promise.all(keys
      .filter(key => cachePrefixes.some(prefix => key.startsWith(prefix)))
      .map(key => caches.delete(key)));
  }

  async function disableStaffServiceWorker() {
    if (!('serviceWorker' in navigator)) return;

    const registrations = await navigator.serviceWorker.getRegistrations();
    await Promise.all(registrations
      .filter(reg => reg.scope === `${window.location.origin}/` || reg.scope.startsWith(window.location.origin))
      .map(reg => reg.unregister()));

    await clearSharannOsCaches();
  }

  if ('serviceWorker' in navigator) {
    window.addEventListener('load', () => {
      if (!shouldEnablePwa) {
        disableStaffServiceWorker().catch(() => {
          // Staff/admin pages must remain regular live pages even if cleanup fails.
        });
        return;
      }

      navigator.serviceWorker.register('/service-worker.js', { scope: '/' }).catch(() => {
        // PWA enhancement failed; the app remains fully usable online.
      });
    });
  }

  window.addEventListener('pageshow', event => {
    if (event.persisted) {
      setNetworkState();
    }
  });
})();
