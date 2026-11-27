// Minimal service worker: makes the mobile page installable. No offline cache of credential data (privacy).
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('fetch', () => { });
