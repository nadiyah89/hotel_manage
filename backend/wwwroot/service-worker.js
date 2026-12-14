const CACHE_VERSION = 'sharannos-static-v2';
const STATIC_ASSETS = [
  '/offline.html',
  '/site.webmanifest',
  '/uploads/brand/sharannos-logo-transparent.png',
  '/uploads/brand/android-chrome-192x192.png',
  '/uploads/brand/android-chrome-512x512.png',
  '/css/sharannos-tokens.css',
  '/css/sharannos-shell.css',
  '/css/sharannos-operations.css',
  '/css/sharannos-guest-portal.css',
  '/js/sharannos-shell.js',
  '/js/sharannos-pwa.js'
];

const NEVER_CACHE_PATHS = [
  '/AdminAuth/',
  '/Accounts/',
  '/Automation/',
  '/BreakfastRoster/',
  '/Dashboard/',
  '/FoodMenu/',
  '/GuestBookings/',
  '/GuestServices/',
  '/Housekeeping/',
  '/Finance/',
  '/ManageRoom/',
  '/OperationalAttention/',
  '/Payment',
  '/PaymentWebhook',
  '/Profile/',
  '/GuestPortal/Access/',
  '/GuestPortal/OrderFood',
  '/GuestPortal/RequestService',
  '/GuestPortal/RequestTrayPickup',
  '/FoodOrders/',
  '/NightAudit',
  '/RoomService/CheckOut',
  '/health'
];

const OFFLINE_NAVIGATION_PATHS = [
  '/GuestPortal',
  '/Palace'
];

self.addEventListener('install', event => {
  event.waitUntil(
    caches.open(CACHE_VERSION)
      .then(cache => cache.addAll(STATIC_ASSETS))
      .then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', event => {
  event.waitUntil(
    caches.keys()
      .then(keys => Promise.all(keys.filter(key => key !== CACHE_VERSION).map(key => caches.delete(key))))
      .then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  const isSensitive = NEVER_CACHE_PATHS.some(path => url.pathname.startsWith(path));
  if (isSensitive) return;

  if (request.mode === 'navigate') {
    const canUseOfflineFallback = OFFLINE_NAVIGATION_PATHS.some(path =>
      url.pathname === path || url.pathname.startsWith(`${path}/`));
    if (!canUseOfflineFallback) return;

    event.respondWith(
      fetch(request).catch(() => caches.match('/offline.html'))
    );
    return;
  }

  const isStatic = STATIC_ASSETS.includes(url.pathname) ||
    url.pathname.startsWith('/admin-assets/') ||
    url.pathname.startsWith('/uploads/brand/') ||
    url.pathname.startsWith('/images/');

  if (!isStatic) return;

  event.respondWith(
    caches.match(request).then(cached => {
      if (cached) return cached;
      return fetch(request).then(response => {
        if (response.ok) {
          const copy = response.clone();
          caches.open(CACHE_VERSION).then(cache => cache.put(request, copy));
        }
        return response;
      });
    })
  );
});
