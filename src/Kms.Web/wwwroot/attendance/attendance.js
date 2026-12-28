const byId = id => document.getElementById(id);
const csrf = document.querySelector('meta[name="attendance-token"]').content;
const api = '/api/attendance';
const labels = {
    CheckedIn: 'Đã đến lớp', CheckedOut: 'Đã bàn giao', Excused: 'Nghỉ có phép',
    Unexcused: 'Nghỉ chưa có phép', Pending: 'Chờ duyệt', Approved: 'Đã duyệt', Rejected: 'Đã từ chối'
};
let snapshot;
let cameraStream;
let scanVersion = 0;
let classVersion = 0;
let dashboardVersion = 0;
let qrVersion = 0;
let qrTimer;
let qrSession;
let qrAutoClass;

function feedback(message, failed = false) {
    const notice = byId('feedback');
    notice.hidden = !message;
    notice.dataset.error = failed;
    notice.textContent = message;
}

async function request(path, body) {
    const headers = { Accept: 'application/json' };
    const options = { headers, cache: 'no-store' };
    if (body !== undefined) {
        options.method = 'POST';
        headers['X-Kms-Attendance'] = csrf;
        if (body instanceof FormData) options.body = body;
        else {
            headers['Content-Type'] = 'application/json';
            options.body = JSON.stringify(body);
        }
    }
    const response = await fetch(api + path, options);
    if (response.redirected || response.status === 401)
        throw Object.assign(new Error('Hãy đăng nhập lại để tiếp tục.'), { status: 401 });
    if (response.status === 204) return;
    const data = response.headers.get('Content-Type')?.includes('json') ? await response.json() : null;
    if (!response.ok)
        throw Object.assign(new Error(data?.message ?? 'Không thể thực hiện thao tác này.'), { status: response.status });
    return data;
}

function optionsFor(select, items) {
    const signature = JSON.stringify(items);
    if (select.dataset.items === signature) return;
    const previous = select.value;
    select.replaceChildren(...items.map(item => new Option(item.name, item.key)));
    if ([...select.options].some(option => option.value === previous)) select.value = previous;
    select.dataset.items = signature;
}

function list(id, items, empty, draw, scope = '') {
    const target = byId(id);
    const signature = JSON.stringify([scope, items]);
    if (target.dataset.items === signature) return;
    const rows = items.map(item => {
        const row = document.createElement('li');
        draw(row, item);
        return row;
    });
    if (rows.length === 0) {
        const row = document.createElement('li');
        row.className = 'empty-row';
        row.textContent = empty;
        rows.push(row);
    }
    target.replaceChildren(...rows);
    target.dataset.items = signature;
}

function rowText(row, title, detail) {
    const name = document.createElement('strong');
    name.className = 'row-title';
    name.textContent = title;
    row.append(name);
    if (!detail) return;
    const line = document.createElement('span');
    line.className = 'row-detail';
    line.textContent = detail;
    row.append(line);
}

function statusBadge(status) {
    const badge = document.createElement('span');
    badge.className = 'status';
    badge.dataset.status = status;
    badge.textContent = labels[status] ?? status;
    return badge;
}

async function run(action, button) {
    if (button) button.disabled = true;
    try { await action(); }
    catch (error) { feedback(error.message, true); }
    finally { if (button) button.disabled = false; }
}

function onSubmit(id, handler) {
    byId(id).addEventListener('submit', event =>
        window.kmsSubmitOnce(event, () => run(() => handler(event.currentTarget, event.submitter), event.submitter)));
}

function action(row, title, handler, variant = '') {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = variant ? `button button-${variant}` : 'button';
    button.textContent = title;
    button.addEventListener('click', () => run(handler, button));
    row.append(button);
    return button;
}

const classPath = () => '/classes/' + byId('classroom').value;
const localDate = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'full'
});
const shortDate = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short'
});

function dateRange(start, end) {
    const from = shortDate.format(new Date(start + 'T12:00:00Z'));
    return start === end ? from : `${from} – ${shortDate.format(new Date(end + 'T12:00:00Z'))}`;
}

function showTime(utc) {
    const instant = /(?:Z|[+-]\d{2}:\d{2})$/.test(utc) ? utc : utc + 'Z';
    return new Intl.DateTimeFormat('vi-VN', {
        timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short'
    }).format(new Date(instant));
}

async function classSnapshot() {
    if (!byId('classroom').value) return;
    const path = classPath();
    const version = ++classVersion;
    const state = await request(path);
    if (classVersion !== version || classPath() !== path) return;
    optionsFor(byId('class-students'), state.students.map(child => ({ key: child.id, name: child.fullName })));
    const names = new Map(state.students.map(child => [child.id, child.fullName]));
    const totalStudents = state.students.length;
    const arrivedCount = state.attendance.filter(item =>
        item.status === 'CheckedIn' || item.status === 'CheckedOut').length;
    const totalSuffix = `/ ${totalStudents} trẻ`;
    byId('stat-students').textContent = totalStudents;
    byId('stat-arrived').textContent = arrivedCount;
    byId('stat-arrived-of').textContent = totalSuffix;
    byId('stat-released').textContent = state.attendance.filter(item => item.status === 'CheckedOut').length;
    byId('stat-released-of').textContent = totalSuffix;
    byId('stat-pickup').textContent = state.waiting.length;
    updateClassBadge(arrivedCount, totalStudents);

    const attendance = state.attendance.map(item => ({ ...item, title: names.get(item.studentId) ?? item.studentId }));
    list('attendance-list', attendance, 'Chưa có điểm danh hôm nay.', (row, item) => {
        row.className = 'attendance-row';
        const details = document.createElement('div');
        rowText(details, item.title, item.temperatureCelsius == null ? '' : `${item.temperatureCelsius} °C`);
        row.append(details, statusBadge(item.status));
    }, path);
    function showPickupFeedback(message, failed = false) {
        const notice = byId('pickup-feedback');
        notice.dataset.error = failed;
        notice.textContent = message;
        notice.hidden = false;
        notice.scrollIntoView({ block: 'nearest' });
    }

    function renderPickupActions(row, item) {
        const actions = document.createElement('div');
        actions.className = 'actions';
        row.append(actions);
        const release = action(actions, 'Xác nhận đã đón', async () => {
            const verified = item.atGate
                ? await window.kmsActionDialog('Đối chiếu khuôn mặt, họ tên và giấy tờ gốc trước khi bàn giao', {
                    reason: true, action: 'Xác nhận đã đón', fieldLabel: 'Bốn số cuối trên giấy tờ gốc', digits: true
                })
                : await window.kmsActionDialog('Xác nhận đã đối chiếu đúng người đón và bàn giao trẻ?');
            if (!verified) return;
            try {
                await request(path + `/pickups/${item.id}`, { approve: true, identityLastFour: item.atGate ? verified : null });
            } catch (error) {
                showPickupFeedback(error.message, true);
                return;
            }
            showPickupFeedback('Đã xác nhận bàn giao trẻ.');
            await classSnapshot();
        });
        if (item.pickupDelegationId !== null) {
            release.disabled = true;
            const image = document.createElement('img');
            image.alt = 'Chân dung đối chiếu người đón hộ';
            image.addEventListener('load', () => { release.disabled = false; }, { once: true });
            image.addEventListener('error', () => {
                showPickupFeedback('Không tải được ảnh đối chiếu. Hãy tải lại trước khi bàn giao.', true);
            }, { once: true });
            row.insertBefore(image, actions);
            image.src = api + path + `/pickups/${item.id}/portrait`;
        }
        action(actions, 'Từ chối và báo động', async () => {
            const reason = await window.kmsActionDialog('Từ chối bàn giao', { reason: true, action: 'Từ chối và báo động' });
            if (!reason) return;
            await request(path + `/pickups/${item.id}`, { approve: false, reason });
            feedback('Đã từ chối bàn giao và ghi nhận cảnh báo.');
            await classSnapshot();
        }, 'danger');
    }
    const gateRequests = new Map(state.waiting.filter(item => item.atGate).map(item => [item.pickupDelegationId, item]));
    list('pickup-list', state.waiting.filter(item => !item.atGate), 'Chưa có yêu cầu đón qua QR cần xử lý.', (row, item) => {
        rowText(row, item.fullName, `Người đón: ${item.recipient}`);
        renderPickupActions(row, item);
    }, path);
    const gateAuthorizations = (state.gateAuthorizations || []).map(item => ({ ...item, waiting: gateRequests.get(item.id) }));
    list('gate-pickup-list', gateAuthorizations, 'Chưa có đăng ký đón hộ sắp tới của lớp.', (row, item) => {
        rowText(row, item.fullName, `${dateRange(item.day, item.day)} · Người đón: ${item.delegateName}`);
        if (item.waiting && item.canCheckAtGate) {
            renderPickupActions(row, item.waiting);
            return;
        }
        const checkAtGate = action(row, 'Đối chiếu người đón', async () => {
            await request(path + `/gate-pickup/${item.id}`, {});
            await classSnapshot();
        });
        checkAtGate.disabled = !item.canCheckAtGate;
        if (checkAtGate.disabled) {
            const note = document.createElement('small');
            note.className = 'row-detail';
            note.id = `gate-availability-${item.id}`;
            note.textContent = item.alreadyReleased ? 'Trẻ đã được bàn giao.'
                : item.day === snapshot.today && !item.hasCheckedIn
                    ? 'Trẻ chưa check-in. Có thể đối chiếu sau khi trẻ đã đến lớp.'
                    : `Có thể đối chiếu vào ngày ${dateRange(item.day, item.day)} khi trẻ đã check-in.`;
            checkAtGate.setAttribute('aria-describedby', note.id);
            row.append(note);
        }
    }, path);
    list('leave-list', state.pending, 'Chưa có đơn nghỉ chờ duyệt.', (row, item) => {
        rowText(row, item.fullName, `${dateRange(item.startsOn, item.endsOn)} · ${item.reason}`);
        const actions = document.createElement('div');
        actions.className = 'actions';
        row.append(actions);
        action(actions, 'Duyệt', async () => {
            await request(path + `/leave/${item.id}`, { approve: true });
            feedback('Đã duyệt đơn nghỉ.');
            await classSnapshot();
        });
        action(actions, 'Từ chối', async () => {
            const reason = await window.kmsActionDialog('Từ chối đơn nghỉ', { reason: true, action: 'Từ chối đơn' });
            if (!reason) return;
            await request(path + `/leave/${item.id}`, { approve: false, reason });
            feedback('Đã từ chối đơn nghỉ.');
            await classSnapshot();
        }, 'secondary');
    }, path);
}

async function dashboard() {
    const version = ++dashboardVersion;
    const data = await request('/dashboard');
    if (version !== dashboardVersion) return;
    snapshot = data;
    const teacher = snapshot.classes.length > 0;
    const guardian = snapshot.children.length > 0;
    const delegate = snapshot.delegateChildren.length > 0;
    byId('teacher').hidden = !teacher;
    byId('teacher-nav').hidden = !teacher;
    byId('classroom-control').hidden = !teacher;
    byId('guardian').hidden = !guardian;
    byId('workspace-date').textContent = localDate.format(new Date(snapshot.today + 'T12:00:00Z'));
    const previousClass = byId('classroom').value;
    optionsFor(byId('classroom'), snapshot.classes.map(item => ({ key: item.id, name: item.name })));
    if (previousClass && previousClass !== byId('classroom').value) hideQr();
    updateClassBadge();
    const children = snapshot.children.map(child => ({ key: child.id, name: child.fullName }));
    const pickups = [
        ...snapshot.children.filter(child => child.canPickUp).map(child => ({ key: String(child.id), name: child.fullName })),
        ...snapshot.delegateChildren.map(child => ({
            key: `${child.id}:${child.delegationId}`, name: `${child.fullName} · đón hộ`
        }))
    ];
    byId('pickup').hidden = pickups.length === 0;
    optionsFor(byId('eligible-children'), pickups);
    if (pickups.length && linkedQr) {
        const token = linkedQr;
        linkedQr = null;
        useScannedToken(token);
    }
    const direct = snapshot.children.filter(child => child.canPickUp);
    byId('delegation').hidden = direct.length === 0;
    const notices = teacher || guardian || snapshot.notices.length > 0;
    for (const badge of document.querySelectorAll('[data-menu-unread="/attend"], [data-unread-for="/attend"]')) {
        badge.textContent = snapshot.unreadCount;
        badge.hidden = snapshot.unreadCount === 0;
        badge.setAttribute('aria-label', snapshot.unreadCount + ' thông báo chưa đọc');
    }
    const markAll = document.querySelector('[data-read-module="/attend"]');
    if (markAll) markAll.hidden = snapshot.unreadCount === 0;
    byId('family-nav').hidden = !(guardian || delegate || notices);
    byId('nav-scan').hidden = pickups.length === 0;
    byId('nav-authorization').hidden = direct.length === 0;
    byId('nav-leave').hidden = !guardian;
    byId('nav-notices').hidden = !notices;
    const hasScope = teacher || guardian || delegate || notices;
    const subnav = byId('attend-subnav');
    if (subnav) subnav.hidden = !hasScope;
    const roleLabel = byId('role-label');
    const serverRole = roleLabel?.dataset.serverRole?.trim();
    const resolvedRole = serverRole || (teacher ? 'Giáo viên' : guardian ? 'Phụ huynh' : delegate ? 'Người đón hộ' : notices ? 'Thông báo' : '');
    roleLabel.hidden = !resolvedRole;
    roleLabel.textContent = resolvedRole;
    byId('workspace-empty').hidden = hasScope;
    const description = byId('workspace-description');
    description.hidden = false;
    description.textContent = teacher ? 'Theo dõi lớp, bàn giao trẻ và chốt suất ăn trong ngày.'
        : guardian ? 'Gửi yêu cầu đón, đăng ký người đón hộ và theo dõi đơn nghỉ.'
        : delegate ? 'Quét mã lớp để gửi yêu cầu đón trẻ đã được ủy quyền.'
        : notices ? 'Theo dõi cập nhật bàn giao trẻ từ nhà trường.'
        : 'Theo dõi điểm danh lớp, quét mã QR đón trẻ và quản lý ủy quyền đón hộ.';
    optionsFor(byId('delegation-children'), direct.map(child => ({ key: child.id, name: child.fullName })));
    optionsFor(byId('leave-children'), children);
    const delegationDay = byId('delegation').elements.day;
    delegationDay.min = snapshot.firstDelegationDay;
    delegationDay.max = snapshot.lastDelegationDay;
    if (!delegationDay.value || delegationDay.value < delegationDay.min)
        delegationDay.value = delegationDay.min;
    byId('delegation-deadline').hidden = snapshot.firstDelegationDay === snapshot.today;
    for (const date of document.querySelectorAll('input[type=date]')) if (!date.value) date.value = snapshot.today;
    const childNames = new Map(snapshot.children.map(child => [child.id, child.fullName]));
    const leave = snapshot.leave.map(item => ({ ...item, title: childNames.get(item.studentId) ?? item.studentId }));
    list('guardian-leave', leave, 'Bạn chưa gửi đơn nghỉ.', (row, item) => {
        row.className = 'attendance-row';
        const details = document.createElement('div');
        const dates = dateRange(item.startsOn, item.endsOn);
        rowText(details, item.title, item.reviewNotes ? `${dates} · ${item.reviewNotes}` : dates);
        if (item.days?.length) {
            const breakdown = document.createElement('ul');
            breakdown.className = 'leave-days';
            const mealStatus = {
                Rejected: 'Đơn bị từ chối',
                Refundable: 'Đủ điều kiện hoàn tiền ăn',
                NotRefundable: 'Đã chốt, không đủ điều kiện hoàn tiền ăn',
                Late: 'Không đủ điều kiện hoàn tiền ăn',
                PendingReview: 'Chờ giáo viên duyệt',
                PendingClose: 'Chờ lớp chốt suất ăn'
            };
            for (const day of item.days) {
                const line = document.createElement('li');
                const late = day.sentAfterCutoff && day.mealStatus !== 'Rejected' ? ' · Gửi từ 08:00' : '';
                line.textContent = `${dateRange(day.day, day.day)} · ${mealStatus[day.mealStatus]}${late}`;
                breakdown.append(line);
            }
            details.append(breakdown);
        }
        row.append(details, statusBadge(item.status));
    });
    byId('notices').hidden = !notices;
    list('notices-list', snapshot.notices, 'Chưa có thông báo đón trẻ.', (row, item) => {
        rowText(row, item.title, `${showTime(item.createdAtUtc)} · ${item.body}`);
    });
    updateNavigation();
    autoShowPickupQr();
    await classSnapshot();
}

function updateNavigation() {
    const links = document.querySelectorAll('.sidebar-nav a');
    const target = [...links].find(link => !link.closest('[hidden]') && link.hash === location.hash);
    for (const link of links) {
        if (link === (target ?? links[0])) link.setAttribute('aria-current', 'location');
        else link.removeAttribute('aria-current');
    }
}

window.addEventListener('hashchange', () => {
    updateNavigation();
    autoShowPickupQr();
});
updateNavigation();

function updateClassBadge(arrived, total) {
    const badge = byId('subnav-class-badge');
    if (!badge) return;
    const visible = !byId('teacher').hidden && typeof total === 'number';
    badge.hidden = !visible;
    if (!visible) return;
    badge.textContent = arrived > 0
        ? `Hôm nay: ${arrived}/${total} trẻ đã đến`
        : (total > 0 ? `Hôm nay: Chưa có trẻ check-in` : 'Lớp chưa có trẻ');
}

byId('refresh').addEventListener('click', () => run(dashboard, byId('refresh')));
byId('classroom').addEventListener('change', () => {
    updateClassBadge();
    hideQr();
    autoShowPickupQr();
    byId('meal-result').textContent = '';
    for (const id of ['attendance-list', 'pickup-list', 'leave-list']) {
        byId(id).replaceChildren();
        delete byId(id).dataset.items;
    }
    optionsFor(byId('class-students'), []);
    for (const id of ['stat-students', 'stat-arrived', 'stat-released', 'stat-pickup']) {
        byId(id).textContent = '—';
    }
    for (const id of ['stat-arrived-of', 'stat-released-of']) {
        byId(id).textContent = '';
    }
    run(classSnapshot);
});

function autoShowPickupQr() {
    if (location.hash !== '#pickup-panel') {
        qrAutoClass = undefined;
        return;
    }
    const classroom = byId('classroom').value;
    if (!classroom || document.hidden || qrAutoClass === classroom) return;
    qrAutoClass = classroom;
    if (!qrSession && !byId('open-qr').disabled) void showQr();
}

function hideQr() {
    qrVersion++;
    clearTimeout(qrTimer);
    qrSession = null;
    byId('qr-box').hidden = true;
    byId('hide-qr').hidden = true;
    byId('open-qr').hidden = false;
    byId('open-qr').disabled = false;
}

function tickQr() {
    clearTimeout(qrTimer);
    if (!qrSession || document.hidden) return;
    const remaining = Math.ceil((qrSession.deadline - performance.now()) / 1000);
    if (remaining <= 0) {
        byId('qr-image').hidden = true;
        byId('qr-link').hidden = true;
        byId('qr-countdown').textContent = 'Đang tạo mã QR mới…';
        void showQr(qrSession.id);
        return;
    }
    const seconds = String(remaining % 60).padStart(2, '0');
    byId('qr-countdown').textContent = `Tự đổi mã sau ${Math.floor(remaining / 60)}:${seconds}`;
    qrTimer = setTimeout(tickQr, 1000);
}

async function showQr(previousId) {
    const path = classPath();
    const version = ++qrVersion;
    const button = byId('open-qr');
    clearTimeout(qrTimer);
    button.disabled = true;
    try {
        const endpoint = previousId === undefined ? '/qr' : `/qr/${previousId}/renew`;
        const result = await request(path + endpoint, {});
        if (version !== qrVersion || classPath() !== path) return;
        qrSession = { id: result.sessionId, deadline: performance.now() + result.remainingMs };
        byId('qr-image').src = 'data:image/png;base64,' + result.png;
        byId('qr-image').hidden = false;
        byId('qr-link').href = result.url;
        byId('qr-link').hidden = false;
        byId('qr-expiry').textContent = 'Hết hạn ' + showTime(result.expires);
        byId('qr-box').hidden = false;
        byId('hide-qr').hidden = false;
        button.hidden = true;
        tickQr();
    } catch (error) {
        if (version !== qrVersion || classPath() !== path) return;
        if (previousId !== undefined && (error.status === 425 || !error.status || error.status >= 500)) {
            byId('qr-countdown').textContent = error.status === 425 ? 'Đang đổi mã QR…' : 'Chưa kết nối được. Sẽ thử lại sau vài giây.';
            qrTimer = setTimeout(tickQr, error.status === 425 ? 1000 : 5000);
        } else {
            hideQr();
            feedback(error.message, true);
        }
    } finally {
        if (version === qrVersion) button.disabled = false;
    }
}

byId('open-qr').addEventListener('click', () => void showQr());
byId('hide-qr').addEventListener('click', hideQr);
document.addEventListener('visibilitychange', () => {
    if (document.hidden) clearTimeout(qrTimer);
    else {
        autoShowPickupQr();
        if (!byId('open-qr').disabled) tickQr();
    }
});

onSubmit('check-in', async form => {
    const data = new FormData(form);
    await request(classPath() + '/check-in', {
        studentId: Number(data.get('studentId')), temperature: Number(data.get('temperature'))
    });
    form.elements.temperature.value = '';
    feedback('Đã ghi điểm danh.');
    await classSnapshot();
});

function tokenFrom(value) {
    const text = value.trim();
    const tokenPattern = /^[\w-]{43}$/;
    if (tokenPattern.test(text)) return text;
    try {
        const url = new URL(text);
        const token = new URLSearchParams(url.hash.slice(1)).get('qr');
        if (url.origin === location.origin && token && tokenPattern.test(token)) return token;
    } catch { /* Invalid pasted content is handled by the form. */ }
    return null;
}

function scanFeedback(message, failed = false) {
    const status = byId('scan-result');
    status.textContent = message;
    status.dataset.error = failed;
}

const scanForm = byId('scan');
const scanVideo = byId('camera');
const startCameraButton = byId('start-camera');
const stopCameraButton = byId('stop-camera');
const canScanLive = window.isSecureContext && !!navigator.mediaDevices?.getUserMedia && typeof window.jsQR === 'function';

function useScannedToken(token) {
    scanForm.elements.token.value = token;
    byId('qr-manual-field').hidden = true;
    scanForm.hidden = false;
    scanFeedback('Đã nhận mã QR. Kiểm tra tên trẻ rồi gửi yêu cầu đón.');
    byId('scan-result').focus();
}

const pageToken = new URLSearchParams(location.hash.slice(1)).get('qr');
let linkedQr = pageToken ? tokenFrom(pageToken) : null;
if (pageToken) {
    history.replaceState(null, '', location.pathname + location.search);
}

onSubmit('scan', async form => {
    const [student, delegation] = byId('eligible-children').value.split(':');
    const token = tokenFrom(form.elements.token.value);
    if (!token) {
        scanFeedback('Hãy quét hoặc dán đúng mã QR của lớp.', true);
        return;
    }
    try {
        await request('/scan', { studentId: Number(student), delegationId: delegation ? Number(delegation) : null, token });
        form.elements.token.value = '';
        form.hidden = true;
        scanFeedback('Đã gửi yêu cầu đón trẻ. Vui lòng chờ giáo viên xác nhận.');
        byId('scan-result').focus();
    } catch (error) {
        scanFeedback(error.message, true);
        byId('scan-result').focus();
    }
});

onSubmit('delegation', async form => {
    const notice = byId('delegation-feedback');
    const showResult = (message, failed) => {
        notice.textContent = message;
        notice.dataset.error = failed;
        notice.hidden = !message;
    };
    const photo = form.elements.photo.files[0];
    if (!photo || photo.size < 12 || photo.size > 2 * 1024 * 1024) {
        showResult('Hãy chọn ảnh JPEG hoặc PNG dung lượng tối đa 2 MB.', true);
        byId('delegation-photo').focus();
        return;
    }
    showResult('', false);
    try {
        await request('/delegations', new FormData(form));
        form.elements.identityNumber.value = '';
        form.elements.photo.value = '';
        form.elements.photo.dispatchEvent(new Event('change', { bubbles: true }));
        showResult('Đã đăng ký đón hộ. Người đón mang theo CCCD để giáo viên đối chiếu tại cổng.', false);
    } catch (error) {
        showResult(error.message, true);
    }
});
onSubmit('leave', async form => {
    const data = Object.fromEntries(new FormData(form));
    await request('/leave', { ...data, studentId: Number(data.studentId) });
    form.elements.reason.value = '';
    feedback('Đã gửi đơn nghỉ để giáo viên duyệt.');
    await dashboard();
});
onSubmit('meal', async (form, button) => {
    const path = classPath() + '/meals/' + form.elements.day.value;
    if (button?.value === 'close') {
        if (!await window.kmsActionDialog('Chốt danh sách suất ăn của ngày đã chọn?', { action: 'Chốt suất ăn' })) return;
        await request(path, {});
    }
    const result = await request(path);
    const entries = result.entries;
    byId('meal-result').textContent = `${result.closedAtUtc ? 'Đã chốt' : 'Tạm tính'} · ${entries.length} trẻ · ` +
        `${entries.filter(item => item.mealsServed).length} suất ăn · ${entries.filter(item => item.isRefundable).length} lượt đủ điều kiện hoàn.`;
    await classSnapshot();
});

function stopCamera() {
    ++scanVersion;
    const stream = cameraStream;
    cameraStream = null;
    stream?.getTracks().forEach(track => track.stop());
    scanVideo.srcObject = null;
    byId('qr-viewfinder').hidden = true;
    stopCameraButton.hidden = true;
    startCameraButton.hidden = !canScanLive;
}

function resetScanResult() {
    scanForm.hidden = true;
    scanForm.elements.token.value = '';
}

function decodeQr(context, width, height, options) {
    const { data } = context.getImageData(0, 0, width, height);
    const code = window.jsQR(data, width, height, options);
    return code?.data ?? null;
}

async function startCamera() {
    stopCamera();
    resetScanResult();
    const version = scanVersion;
    startCameraButton.hidden = true;
    stopCameraButton.hidden = false;
    scanFeedback('Đang mở camera…');
    try {
        const stream = await navigator.mediaDevices.getUserMedia({
            audio: false,
            video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } }
        });
        if (version !== scanVersion) {
            stream.getTracks().forEach(track => track.stop());
            return;
        }
        cameraStream = stream;
        for (const track of stream.getVideoTracks()) {
            track.addEventListener('ended', () => {
                if (cameraStream !== stream) return;
                stopCamera();
                scanFeedback('Camera đã ngừng. Hãy bấm Quét trực tiếp để thử lại.', true);
            }, { once: true });
        }
        scanVideo.srcObject = stream;
        byId('qr-viewfinder').hidden = false;
        await scanVideo.play();
        if (version !== scanVersion) return;

        const canvas = document.createElement('canvas');
        canvas.width = canvas.height = 640;
        const context = canvas.getContext('2d', { willReadFrequently: true });
        scanFeedback('Đưa mã QR của lớp vào trong khung.');
        while (cameraStream === stream) {
            const side = Math.min(scanVideo.videoWidth, scanVideo.videoHeight);
            if (side && scanVideo.readyState >= HTMLMediaElement.HAVE_CURRENT_DATA) {
                context.drawImage(scanVideo, (scanVideo.videoWidth - side) / 2, (scanVideo.videoHeight - side) / 2,
                    side, side, 0, 0, canvas.width, canvas.height);
                const value = decodeQr(context, canvas.width, canvas.height, { inversionAttempts: 'dontInvert' });
                const token = value && tokenFrom(value);
                if (token) {
                    stopCamera();
                    useScannedToken(token);
                    return;
                }
                if (value) scanFeedback('Đây chưa phải mã QR của lớp. Hãy hướng camera vào mã trên máy giáo viên.', true);
            }
            await new Promise(resolve => setTimeout(resolve, 180));
        }
    } catch (error) {
        if (version !== scanVersion) return;
        stopCamera();
        const denied = error.name === 'NotAllowedError' || error.name === 'SecurityError';
        scanFeedback(denied
            ? 'Hãy cấp quyền camera cho trang rồi bấm Quét trực tiếp lại.'
            : 'Không mở được camera. Hãy thử lại hoặc mở Cách quét khác.', true);
    }
}

startCameraButton.hidden = !canScanLive;
byId('scan-camera-help').hidden = canScanLive;
startCameraButton.addEventListener('click', () => void startCamera());
stopCameraButton.addEventListener('click', () => {
    stopCamera();
    scanFeedback('');
    startCameraButton.focus();
});
byId('open-manual-scan').addEventListener('click', () => {
    stopCamera();
    scanForm.hidden = false;
    byId('qr-manual-field').hidden = false;
    scanFeedback('Dán mã hoặc liên kết đón trẻ từ giáo viên.');
    scanForm.elements.token.focus();
});
window.addEventListener('pagehide', stopCamera);
document.addEventListener('visibilitychange', () => {
    if (document.hidden && !stopCameraButton.hidden) {
        stopCamera();
        scanFeedback('Camera đã tạm dừng. Bấm Quét trực tiếp để mở lại.');
    }
});

const qrImageInputs = [byId('qr-camera-photo'), byId('qr-image-file')];
for (const input of qrImageInputs) {
    input.addEventListener('change', async () => {
        const file = input.files[0];
        if (!file) return;
        input.value = '';
        stopCamera();
        const version = scanVersion;
        for (const control of qrImageInputs) control.disabled = true;
        resetScanResult();
        scanFeedback('Đang đọc ảnh QR…');
        const objectUrl = URL.createObjectURL(file);
        try {
            const image = new Image();
            image.src = objectUrl;
            await image.decode();
            if (version !== scanVersion) return;
            const scale = Math.min(1, 1600 / Math.max(image.naturalWidth, image.naturalHeight));
            const canvas = document.createElement('canvas');
            canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
            canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
            const context = canvas.getContext('2d', { willReadFrequently: true });
            context.drawImage(image, 0, 0, canvas.width, canvas.height);
            const value = decodeQr(context, canvas.width, canvas.height);
            const token = value && tokenFrom(value);
            if (token) useScannedToken(token);
            else scanFeedback('Chưa đọc được mã QR của lớp. Hãy chụp rõ hơn hoặc chọn Dán mã QR.', true);
        } catch {
            if (version === scanVersion) scanFeedback('Không đọc được ảnh. Hãy thử ảnh JPEG hoặc PNG.', true);
        } finally {
            URL.revokeObjectURL(objectUrl);
            for (const control of qrImageInputs) control.disabled = false;
        }
    });
}

run(dashboard);
setInterval(() => {
    if (!document.hidden && snapshot) dashboard().catch(() => {});
}, 7000);
