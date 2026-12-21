const journalUrl = new URL('/so-lien-lac', self.location.origin).href;

self.addEventListener('push', event => {
    let id;
    try { id = event.data?.json().id; } catch { /* A generic notice still works. */ }
    event.waitUntil(self.registration.showNotification('Sổ liên lạc KMS', {
        body: 'Bạn có thông báo mới. Mở KMS để xem.',
        tag: typeof id === 'number' ? 'kms-journal-' + id : 'kms-journal'
    }));
});

self.addEventListener('notificationclick', event => {
    event.notification.close();
    event.waitUntil((async () => {
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        const journal = windows.find(client => new URL(client.url).pathname === '/so-lien-lac');
        if (journal) return journal.focus();
        return self.clients.openWindow(journalUrl);
    })());
});
