const form = document.getElementById('journal-push');
const enable = document.getElementById('enable-push');
const disable = document.getElementById('disable-push');
const status = document.getElementById('push-status');
const supported = window.isSecureContext && 'serviceWorker' in navigator &&
    'PushManager' in window && 'Notification' in window;

if (!supported) {
    enable.disabled = true;
    disable.disabled = true;
    status.textContent = 'Thông báo thiết bị cần HTTPS và trình duyệt hỗ trợ Web Push.';
}

async function save(subscription, removing) {
    const body = new URLSearchParams(new FormData(form));
    body.set('endpoint', subscription.endpoint);
    body.set('disable', removing);
    if (!removing) {
        const keys = subscription.toJSON().keys;
        body.set('publicKey', keys.p256dh);
        body.set('authSecret', keys.auth);
    }
    const response = await fetch(form.action, { method: 'POST', body, redirect: 'error' });
    if (response.status !== 204) throw new Error('Could not save subscription');
}

async function run(action) {
    enable.disabled = disable.disabled = true;
    try { await action(); }
    catch { status.textContent = 'Chưa cập nhật được thông báo thiết bị. Hãy kiểm tra quyền và thử lại.'; }
    finally { enable.disabled = disable.disabled = false; }
}

enable.addEventListener('click', () => run(async () => {
    if (await Notification.requestPermission() !== 'granted') {
        status.textContent = 'Hãy cấp quyền thông báo trong cài đặt trình duyệt.';
        return;
    }
    await navigator.serviceWorker.register('/journal-worker.js', { scope: '/so-lien-lac' });
    const registration = await navigator.serviceWorker.ready;
    const subscription = await registration.pushManager.getSubscription() ??
        await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: form.dataset.pushKey });
    await save(subscription, false);
    status.textContent = 'Đã bật thông báo trên thiết bị này.';
}));

disable.addEventListener('click', () => run(async () => {
    const registration = await navigator.serviceWorker.getRegistration('/so-lien-lac');
    const subscription = await registration?.pushManager.getSubscription();
    if (subscription) {
        await save(subscription, true);
        await subscription.unsubscribe();
    }
    status.textContent = 'Đã tắt thông báo trên thiết bị này.';
}));
