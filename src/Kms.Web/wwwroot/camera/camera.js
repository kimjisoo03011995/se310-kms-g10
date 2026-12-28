(() => {
    const token = document.querySelector('meta[name="camera-token"]')?.content ?? "";
    const state = { workspace: null, selectedId: null, pages: {}, followedLink: false };

    const $ = (id) => document.getElementById(id);
    const fullLocalDate = new Intl.DateTimeFormat("vi-VN", {
        timeZone: "Asia/Ho_Chi_Minh", dateStyle: "full"
    });
    const fmtFullDate = (isoDate) => {
        if (!isoDate) return "—";
        const text = fullLocalDate.format(new Date(`${isoDate}T12:00:00Z`));
        return text ? text.charAt(0).toUpperCase() + text.slice(1) : text;
    };
    const fmtTime = (iso) => {
        if (!iso) return "—";
        const normalized = /(?:Z|[+-]\d{2}:\d{2})$/.test(String(iso)) ? iso : `${iso}Z`;
        const d = new Date(normalized);
        const day = d.toLocaleDateString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" });
        const time = d.toLocaleTimeString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", hour: "2-digit", minute: "2-digit", hour12: false });
        return `${day} · ${time}`;
    };
    const statusLabels = {
        PendingReview: "Chờ giáo viên duyệt",
        Approved: "Đã duyệt",
        Rejected: "Từ chối",
        Closed: "Đã đóng biên bản",
        Queued: "Đang chờ trích xuất",
        Running: "Đang trích xuất NVR",
        Succeeded: "Đã có clip watermark",
        Failed: "Trích xuất thất bại"
    };

    function showFeedback(message, isError = false) {
        const el = isError && $("detail-panel").open ? $("detail-feedback") : $("feedback");
        el.textContent = message;
        el.dataset.error = String(isError);
        el.hidden = !message;
    }

    async function api(url, options = {}) {
        const headers = new Headers(options.headers || {});
        if (options.method && options.method !== "GET") {
            headers.set("X-Kms-Attendance", token);
        }
        const response = await fetch(url, { credentials: "same-origin", ...options, headers });
        if (response.status === 204) return null;
        const data = await response.json().catch(() => null);
        if (!response.ok) {
            throw new Error(data?.message || `Yêu cầu thất bại (${response.status}).`);
        }
        return data;
    }

    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text ?? "";
        return div.innerHTML;
    }

    function renderRoleLabel(roles) {
        const el = $("role-label");
        const serverRole = el?.dataset.serverRole?.trim();
        const names = [];
        if (roles.isManagement) names.push("Ban giám hiệu");
        if (roles.isTechnician) names.push("Kỹ thuật camera");
        if (roles.isTeacher) names.push(serverRole || "Giáo viên");
        if (roles.isGuardian) names.push("Phụ huynh");
        el.textContent = serverRole || (names.length ? names.join(" · ") : "Tài khoản");
        el.hidden = false;
    }

    function syncCamerasForStudent() {
        const ws = state.workspace;
        if (!ws) return;
        const studentId = Number($("request-student").value);
        const student = ws.students.find((s) => s.id === studentId);
        const cameraSelect = $("request-camera");
        const matching = student
            ? ws.cameras.filter((c) => c.isActive && c.classroomId === student.classroomId)
            : ws.cameras.filter((c) => c.isActive);
        cameraSelect.innerHTML = matching.length
            ? matching.map((c) => {
                const nameHasRoom = c.classroomName && c.name.toLowerCase().includes(c.classroomName.toLowerCase());
                const label = nameHasRoom || !c.classroomName
                    ? `${c.name} (lưu ${c.retentionDays} ngày)`
                    : `${c.classroomName} · ${c.name} (lưu ${c.retentionDays} ngày)`;
                return `<option value="${c.id}">${escapeHtml(label)}</option>`;
            }).join("")
            : `<option value="">Chưa có camera đang hoạt động cho lớp này</option>`;
    }

    function pageItems(id, rows, render, size = 3) {
        const list = $(id);
        let nav = $(id + "-pages");
        if (!nav) {
            nav = document.createElement("nav");
            nav.id = id + "-pages";
            nav.className = "camera-pagination";
            nav.setAttribute("aria-label", "Trang của " + list.closest("section, dialog").querySelector("h2").textContent.trim());
            list.after(nav);
        }
        const pages = Math.max(1, Math.ceil(rows.length / size));
        const current = Math.min(state.pages[id] || 1, pages);
        state.pages[id] = current;
        nav.hidden = pages <= 1;
        nav.replaceChildren();
        const addPage = (label, number, selected = false, disabled = false) => {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "button button-secondary button-sm";
            button.textContent = label;
            button.disabled = disabled;
            if (selected) button.setAttribute("aria-current", "page");
            button.addEventListener("click", () => {
                state.pages[id] = number;
                render(rows);
                ($(id + "-pages").querySelector("[aria-current]") || list).focus();
            });
            nav.append(button);
        };
        if (pages > 1) {
            addPage("‹ Trước", current - 1, false, current === 1);
            const first = Math.max(1, Math.min(current - 2, pages - 4));
            for (let i = first; i <= Math.min(pages, first + 4); i++) addPage(String(i), i, i === current);
            addPage("Sau ›", current + 1, false, current === pages);
        }
        return rows.slice((current - 1) * size, current * size);
    }

    function videoLink(id, label) {
        return `<a class="button button-secondary button-sm" href="/api/camera/requests/${id}/clip" target="_blank" rel="noopener" data-view-video="${id}">${label}</a>`;
    }

    function renderArchive(rows) {
        $("clip-archive-list").innerHTML = pageItems("clip-archive-list", rows, renderArchive).map(item => `
            <li><strong>${escapeHtml(item.classroomName)} · ${escapeHtml(item.code)}</strong>
                <span class="row-detail">${fmtTime(item.incidentStartsAtUtc)} – ${fmtTime(item.incidentEndsAtUtc)}</span>
                ${videoLink(item.id, "Mở clip nội bộ")}
            </li>`).join("") || '<li class="empty-row">Chưa có clip được trích xuất.</li>';
    }

    function renderRequestCount(count) {
        for (const badge of document.querySelectorAll('#camera-request-count, [data-menu-unread="/camera"]')) {
            badge.textContent = count;
            badge.hidden = !count;
            badge.setAttribute("aria-label", count + " mục Camera cần xem");
        }
    }

    function renderNoticeCount(count) {
        const badge = $("camera-notice-count");
        if (!badge) return;
        badge.textContent = count;
        badge.hidden = count === 0;
        badge.setAttribute("aria-label", count + " thông báo Camera chưa đọc");
    }

    async function readCameraNotices(input) {
        const snapshot = state.workspace;
        const data = await api("/api/camera/notices/read", {
            method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(input)
        });
        if (!data.marked || snapshot !== state.workspace) return;
        const pending = snapshot.pendingReviewIds.includes(input.requestId);
        snapshot.attentionCount = Math.max(0, snapshot.attentionCount - data.marked + (pending ? 1 : 0));
        snapshot.unreadNoticeCount = Math.max(0, snapshot.unreadNoticeCount - data.marked);
        renderRequestCount(snapshot.attentionCount);
        renderNoticeCount(snapshot.unreadNoticeCount);
    }

    function renderWorkspace(ws) {
        state.workspace = ws;
        renderRequestCount(ws.attentionCount);
        renderNoticeCount(ws.unreadNoticeCount);
        $("workspace-date").textContent = fmtFullDate(ws.today);
        renderRoleLabel(ws.roles);

        const isStaff = ws.roles.isManagement || ws.roles.isTechnician;
        $("staff-stats").hidden = !isStaff || !ws.summary;
        if (isStaff && ws.summary) {
            $("stat-pending").textContent = ws.summary.pendingReview;
            $("stat-open").textContent = ws.summary.approvedOpen;
            $("stat-failed").textContent = ws.summary.failedExportJobs;
            $("stat-closed").textContent = ws.summary.closed;
        }

        const canSubmit = ws.roles.isGuardian && ws.students.length > 0 &&
            ws.students.some(student => ws.cameras.some(camera => camera.isActive && camera.classroomId === student.classroomId));
        if (ws.roles.isTeacher && !ws.roles.isGuardian && !isStaff) {
            $("workspace-title").textContent = "Duyệt yêu cầu camera của lớp";
            $("workspace-description").textContent = "Mở yêu cầu của phụ huynh để duyệt hoặc trả lời.";
            $("requests-title").textContent = "Yêu cầu camera của lớp";
        }
        $("submit-panel").hidden = !canSubmit;
        $("nav-submit").hidden = !canSubmit;
        const requestsPanel = $("requests-panel");
        const column = $(canSubmit ? "camera-secondary" : "camera-primary");
        const before = canSubmit ? column.firstElementChild : $("audit-panel");
        if (requestsPanel.parentElement !== column) column.insertBefore(requestsPanel, before);
        $("camera-grid").classList.toggle("camera-review-only", !canSubmit && !isStaff);
        if (canSubmit) {
            const currentStudent = $("request-student").value;
            const distinctRooms = new Set(ws.students.map((s) => s.classroomId).filter(Boolean));
            const showRoomInStudent = distinctRooms.size > 1;
            $("request-student").innerHTML = ws.students
                .map((s) => `<option value="${s.id}">${escapeHtml(s.fullName)}${showRoomInStudent && s.classroomName ? ` · ${escapeHtml(s.classroomName)}` : ""}</option>`)
                .join("");
            if (currentStudent && ws.students.some((s) => String(s.id) === currentStudent)) {
                $("request-student").value = currentStudent;
            }
            if (!$("incident-date").value) $("incident-date").value = ws.today;
            syncCamerasForStudent();
        }

        $("devices-panel").hidden = !isStaff;
        $("clip-archive").hidden = !isStaff;
        $("nav-archive").hidden = !isStaff;
        if (isStaff) renderArchive(ws.archive || []);
        $("nav-devices").hidden = !isStaff;
        $("audit-panel").hidden = !isStaff;
        $("nav-audit").hidden = !isStaff;
        if (isStaff) {
            $("device-classroom").innerHTML = ws.classrooms
                .map((c) => `<option value="${c.id}">${escapeHtml(c.name)} (${escapeHtml(c.code)})</option>`)
                .join("");
            renderDevices(ws.cameras);
        }

        const statusChip = $("subnav-camera-status");
        if (statusChip) {
            const openCount = (ws.requests || []).filter((r) => r.status !== "Closed" && r.status !== "Rejected").length;
            statusChip.textContent = openCount > 0
                ? `${openCount} đơn đang theo dõi · Tối đa 60 phút/lần`
                : "Lưu trữ nội bộ · Tối đa 60 phút/lần";
        }

        renderRequests(ws.requests);
        updateSubnavActive();

        const urlReq = Number(new URLSearchParams(location.search).get("request"));
        const openedFromLink = !state.followedLink && Number.isSafeInteger(urlReq) && urlReq > 0;
        if (openedFromLink) {
            state.followedLink = true;
            state.selectedId = urlReq;
        }
        if (state.selectedId && (openedFromLink || $("detail-panel").open)) {
            loadDetail(state.selectedId, openedFromLink).catch(err => showFeedback(err.message, true));
        }
    }

    function renderRequests(requests) {
        const list = $("request-list");
        const hint = $("requests-hint");
        if (hint) hint.hidden = !requests.length;
        const visible = pageItems("request-list", requests, renderRequests);
        if (!requests.length) {
            list.innerHTML = `<li class="empty-row">Chưa có yêu cầu trích xuất camera nào trong phạm vi của bạn.</li>`;
            return;
        }
        list.innerHTML = visible.map((r) => {
            const selected = r.id === state.selectedId ? "selected" : "";
            const exportBadge = r.exportStatus ? ` · Trích xuất: ${statusLabels[r.exportStatus] || r.exportStatus}` : "";
            return `<li class="request-row ${selected}">
                <div>
                    <strong class="row-title">${escapeHtml(r.code)} · ${escapeHtml(r.studentName)}</strong>
                    <span class="row-detail">${escapeHtml(r.classroomName)} · ${escapeHtml(r.cameraName)} · ${fmtTime(r.incidentStartsAtUtc)} – ${fmtTime(r.incidentEndsAtUtc)}${escapeHtml(exportBadge)}</span>
                    <div class="actions">
                        ${r.canViewSharedClip ? videoLink(r.id, "Xem video") : ""}
                        <button type="button" class="button button-secondary" data-open-request="${r.id}">Xem chi tiết</button>
                    </div>
                </div>
                <span class="status" data-status="${escapeHtml(r.status)}">${escapeHtml(statusLabels[r.status] || r.status)}</span>
            </li>`;
        }).join("");
    }

    function renderDevices(devices) {
        const list = $("device-list");
        const visible = pageItems("device-list", devices, renderDevices);
        if (!devices.length) {
            list.innerHTML = `<li class="empty-row">Chưa có thiết bị camera nào được cấu hình.</li>`;
            return;
        }
        list.innerHTML = visible.map((d) => `<li class="request-row">
            <div>
                <strong class="row-title">${escapeHtml(d.name)} · ${escapeHtml(d.classroomName)}</strong>
                <span class="row-detail">NVR: ${escapeHtml(d.recorderKey)} · Kênh: ${escapeHtml(d.channelKey)} · Lưu ${d.retentionDays} ngày</span>
            </div>
            <div class="device-row-actions">
                <span class="device-status-pill" data-active="${d.isActive ? "true" : "false"}">${d.isActive ? "Hoạt động" : "Tạm ngưng"}</span>
                <button type="button" class="button button-secondary button-sm" data-edit-device="${d.id}">Chỉnh sửa</button>
            </div>
        </li>`).join("");
    }

    async function loadAudit() {
        if (!state.workspace?.roles.isManagement && !state.workspace?.roles.isTechnician) return;
        const rows = await api("/api/camera/audit");
        renderAudit(rows);
    }

    function renderAudit(rows) {
        const list = $("audit-list");
        const visible = pageItems("audit-list", rows, renderAudit, 5);
        if (!rows.length) {
            list.innerHTML = `<li class="empty-row">Chưa có sự kiện kiểm toán.</li>`;
            return;
        }
        list.innerHTML = visible.map((e) => `<li>
            <strong class="row-title">${escapeHtml(e.action)} · ${escapeHtml(e.resourceKey)} (${escapeHtml(e.outcome)})</strong>
            <span class="row-detail">${escapeHtml(e.actorName)} · ${fmtTime(e.occurredAtUtc)}</span>
        </li>`).join("");
    }

    async function loadDetail(requestId, reveal = false) {
        state.selectedId = requestId;
        if (state.workspace) renderRequests(state.workspace.requests);
        const detail = await api(`/api/camera/requests/${requestId}`);
        if (state.selectedId !== requestId) return;
        const roles = state.workspace.roles;
        const panel = $("detail-panel");
        $("detail-feedback").hidden = true;

        const evidenceHtml = detail.evidence.length
            ? `<div class="sub-card">
                <h3>Ảnh bằng chứng (${detail.evidence.length})</h3>
                <div class="evidence-grid">
                    ${detail.evidence.map((f) => `<a href="/api/camera/requests/${detail.id}/evidence/${f.id}" target="_blank" rel="noopener">
                        <img src="/api/camera/requests/${detail.id}/evidence/${f.id}" alt="${escapeHtml(f.originalName)}">
                    </a>`).join("")}
                </div>
            </div>`
            : "";

        const reviewFormHtml = detail.canReview
            ? `<div class="sub-card">
                <h3>Duyệt yêu cầu xem camera</h3>
                <p class="panel-note">Khi duyệt yêu cầu của phụ huynh, clip trích xuất sẽ được chia sẻ với tài khoản đã gửi yêu cầu.</p>
                <div class="fields form-grid">
                    <label class="full-width">Ghi chú phê duyệt / Lý do từ chối
                        <textarea id="review-notes" rows="2" maxlength="1000" placeholder="Bắt buộc nhập khi từ chối đơn..."></textarea>
                    </label>
                    <div class="actions full-width">
                        <button type="button" class="button" id="btn-approve">Phê duyệt &amp; Trích xuất NVR</button>
                        <button type="button" class="button button-danger" id="btn-reject">Từ chối đơn</button>
                    </div>
                </div>
            </div>`
            : "";

        const jobHtml = detail.job
            ? `<div class="sub-card">
                <h3>Tác vụ trích xuất NVR &amp; Watermark nội bộ</h3>
                <p>Trạng thái: <strong class="status" data-status="${escapeHtml(detail.job.status)}">${escapeHtml(statusLabels[detail.job.status] || detail.job.status)}</strong> · Số lần thử: ${detail.job.attemptCount}</p>
                ${detail.job.failureMessage ? `<p class="row-detail">Lỗi gần nhất: ${escapeHtml(detail.job.failureMessage)}</p>` : ""}
                ${detail.job.sha256 ? `<p class="row-detail">SHA-256: <span class="hash-code">${escapeHtml(detail.job.sha256)}</span></p>` : ""}
                ${(roles.isManagement || roles.isTechnician) && detail.job.status === "Failed" && !detail.minutes
                    ? `<div class="actions"><button type="button" class="button" id="btn-retry-job">Thử lại trích xuất NVR</button></div>`
                    : ""}

            </div>`
            : "";

        const appointmentsHtml = detail.appointments.length && !detail.isSharedWithGuardian ? `<div class="sub-card">
            <h3>Lịch hẹn xem video tại trường</h3>
            <ul class="item-list">
                ${detail.appointments.length ? detail.appointments.map((a) => `<li class="request-row">
                    <div>
                        <strong class="row-title">${fmtTime(a.startsAtUtc)} · ${escapeHtml(a.location)}</strong>
                        <span class="row-detail">${a.cancelledAtUtc ? `Đã hủy lúc ${fmtTime(a.cancelledAtUtc)}` : "Đang có hiệu lực"}</span>
                    </div>
                    ${roles.isManagement && !a.cancelledAtUtc && !detail.minutes
                        ? `<button type="button" class="button button-danger" data-cancel-appt="${a.id}">Hủy lịch</button>`
                        : ""}
                </li>`).join("") : `<li class="empty-row">Chưa có lịch hẹn.</li>`}
            </ul>
        </div>` : "";

        const minutesHtml = detail.minutes
            ? `<div class="sub-card">
                <h3>Biên bản làm việc (Hồ sơ đã đóng)</h3>
                <p>${escapeHtml(detail.minutes.conclusion)}</p>
                <p class="row-detail">Đóng hồ sơ lúc: ${fmtTime(detail.minutes.closedAtUtc)}</p>
                ${detail.minutes.hasSignedDocument
                    ? `<p style="margin-top:.5rem;"><a href="/api/camera/requests/${detail.id}/minutes/document" target="_blank" rel="noopener">Mở bản biên bản có chữ ký</a></p>`
                    : ""}
            </div>`
            : (roles.isManagement && detail.reviewStatus === "Approved" && !detail.isSharedWithGuardian
                ? `<div class="sub-card">
                    <h3>Lập biên bản &amp; đóng hồ sơ sự cố</h3>
                    <form id="minutes-form" class="fields form-grid">
                        <label class="full-width">Kết luận nguyên nhân sự cố &amp; cam kết bảo mật
                            <textarea id="minutes-conclusion" rows="3" maxlength="4000" required></textarea>
                        </label>
                        <label class="full-width">Tệp biên bản đã ký (PDF/JPEG/PNG, tùy chọn, ≤ 10 MB)
                            <input type="file" id="minutes-file" accept="application/pdf,image/jpeg,image/png">
                        </label>
                        <div class="actions full-width"><button type="submit" class="button">Lưu biên bản &amp; Đóng sự cố</button></div>
                    </form>
                </div>`
                : "");

        $("detail-content").innerHTML = `<div class="detail-sections">
            <dl class="detail-meta">
                <div><dt>Mã hồ sơ</dt><dd>${escapeHtml(detail.code)}</dd></div>
                <div><dt>Trạng thái</dt><dd class="status" data-status="${escapeHtml(detail.status)}">${escapeHtml(statusLabels[detail.status] || detail.status)}</dd></div>
                <div><dt>Học sinh / Lớp</dt><dd>${escapeHtml(detail.studentName)} (${escapeHtml(detail.studentCode)}) · ${escapeHtml(detail.classroomName)}</dd></div>
                <div><dt>Camera</dt><dd>${escapeHtml(detail.cameraName)}</dd></div>
                <div><dt>Khung giờ muốn xem</dt><dd>${fmtTime(detail.incidentStartsAtUtc)} – ${fmtTime(detail.incidentEndsAtUtc)}</dd></div>
                <div><dt>Người gửi đơn</dt><dd>${escapeHtml(detail.requesterName)} · ${fmtTime(detail.requestedAtUtc)}</dd></div>
            </dl>
            <div class="sub-card">
                ${detail.reason ? `<h3>Ghi chú yêu cầu</h3><p>${escapeHtml(detail.reason)}</p>` : ""}
                ${detail.reviewNotes ? `<p class="row-detail">Phản hồi duyệt: ${escapeHtml(detail.reviewNotes)}</p>` : ""}
            </div>
            ${evidenceHtml}
            ${reviewFormHtml}
            ${jobHtml}
            ${detail.job?.canViewClip ? videoLink(detail.id, "Xem video ở tab mới") : ""}
            ${appointmentsHtml}
            ${minutesHtml}
        </div>`;
        if (reveal && !panel.open) panel.showModal();
        if (reveal) readCameraNotices({ requestId }).catch(err => showFeedback(err.message, true));

        $("btn-approve")?.addEventListener("click", async () => {
            try {
                await api(`/api/camera/requests/${detail.id}/approve`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ reviewNotes: $("review-notes").value })
                });
                showFeedback("Đã phê duyệt đơn và đưa tác vụ trích xuất vào hàng đợi NVR.");
                await refreshAll();
            } catch (err) { showFeedback(err.message, true); }
        });

        $("btn-reject")?.addEventListener("click", async () => {
            try {
                await api(`/api/camera/requests/${detail.id}/reject`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ reviewNotes: $("review-notes").value })
                });
                showFeedback("Đã từ chối yêu cầu và gửi phản hồi cho phụ huynh.");
                await refreshAll();
            } catch (err) { showFeedback(err.message, true); }
        });

        $("btn-retry-job")?.addEventListener("click", async () => {
            try {
                await api(`/api/camera/requests/${detail.id}/export/retry`, { method: "POST" });
                showFeedback("Đã đưa tác vụ trích xuất trở lại hàng đợi NVR.");
                await refreshAll();
            } catch (err) { showFeedback(err.message, true); }
        });

        $("minutes-form")?.addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
            e.preventDefault();
            try {
                const form = new FormData();
                form.append("conclusion", $("minutes-conclusion").value);
                const file = $("minutes-file").files[0];
                if (file) form.append("signedDocument", file);
                await api(`/api/camera/requests/${detail.id}/minutes`, { method: "POST", body: form });
                showFeedback("Đã lưu biên bản và đóng hồ sơ sự cố.");
                await refreshAll();
            } catch (err) { showFeedback(err.message, true); }
        }));

        panel.querySelectorAll("[data-cancel-appt]").forEach((btn) => {
            btn.addEventListener("click", async () => {
                try {
                    await api(`/api/camera/appointments/${btn.dataset.cancelAppt}/cancel`, { method: "POST" });
                    showFeedback("Đã hủy lịch hẹn.");
                    await refreshAll();
                } catch (err) { showFeedback(err.message, true); }
            });
        });
    }

    async function refreshAll() {
        const ws = await api("/api/camera/workspace");
        renderWorkspace(ws);
        await loadAudit();
    }

    function parseTimeMinutes(val) {
        if (!val || !val.includes(":")) return null;
        const [h, m] = val.split(":").map(Number);
        if (!Number.isFinite(h) || !Number.isFinite(m)) return null;
        return h * 60 + m;
    }

    function formatMinutesToTime(totalMinutes) {
        const clamped = Math.max(0, Math.min(23 * 60 + 59, totalMinutes));
        const h = String(Math.floor(clamped / 60)).padStart(2, "0");
        const m = String(clamped % 60).padStart(2, "0");
        return `${h}:${m}`;
    }

    function updateDurationPreview() {
        const badge = $("duration-preview");
        if (!badge) return;
        const startMin = parseTimeMinutes($("start-time")?.value);
        const endMin = parseTimeMinutes($("end-time")?.value);
        if (startMin === null || endMin === null) {
            badge.hidden = true;
            return;
        }
        const diff = endMin - startMin;
        badge.hidden = false;
        if (diff <= 0) {
            badge.dataset.invalid = "true";
            badge.textContent = "Giờ kết thúc phải sau giờ bắt đầu";
        } else if (diff > 60) {
            badge.dataset.invalid = "true";
            badge.textContent = `Vượt quá 60 phút (${diff} phút)`;
        } else {
            badge.dataset.invalid = "false";
            badge.textContent = `Thời lượng: ${diff} phút`;
        }
    }

    function updateSubnavActive() {
        const links = [...document.querySelectorAll(".sidebar-nav a")].filter((a) => !a.hidden);
        if (!links.length) return;
        const matched = links.find((a) => a.hash === location.hash) || links[0];
        for (const link of links) {
            if (link === matched) link.setAttribute("aria-current", "location");
            else link.removeAttribute("aria-current");
        }
    }

    window.addEventListener("hashchange", updateSubnavActive);
    document.querySelector(".sidebar-nav")?.addEventListener("click", (e) => {
        const link = e.target.closest("a");
        if (!link || link.hasAttribute("data-open-module-notices")) return;
        document.querySelectorAll(".sidebar-nav a").forEach((a) => {
            if (a === link) a.setAttribute("aria-current", "location");
            else a.removeAttribute("aria-current");
        });
    });

    $("start-time")?.addEventListener("input", updateDurationPreview);
    $("end-time")?.addEventListener("input", updateDurationPreview);
    document.querySelectorAll("[data-duration]").forEach((btn) => {
        btn.addEventListener("click", () => {
            const duration = Number(btn.dataset.duration || 30);
            const startInput = $("start-time");
            const endInput = $("end-time");
            let startMin = parseTimeMinutes(startInput.value);
            if (startMin === null) {
                startMin = 8 * 60;
                startInput.value = formatMinutesToTime(startMin);
            }
            endInput.value = formatMinutesToTime(startMin + duration);
            updateDurationPreview();
        });
    });

    $("request-student").addEventListener("change", syncCamerasForStudent);
    $("refresh").addEventListener("click", () => refreshAll().catch((err) => showFeedback(err.message, true)));

    $("submit-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        const submitForm = e.currentTarget;
        const submitButton = submitForm.querySelector("[type=submit]");
        if (submitButton.disabled) return;
        submitButton.disabled = true;
        try {
            const form = new FormData(submitForm);
            const result = await api("/api/camera/requests", { method: "POST", body: form });
            submitForm.reset();
            if (state.workspace?.today) $("incident-date").value = state.workspace.today;
            updateDurationPreview();
            showFeedback(`Đã gửi yêu cầu ${result.code} cho giáo viên lớp.`);
            state.pages["request-list"] = 1;
            state.selectedId = result.id;
            await refreshAll();
        } catch (err) {
            showFeedback(err.message, true);
        } finally {
            submitButton.disabled = false;
        }
    }));

    function resetDeviceForm(closeForm = true) {
        $("device-id").value = "";
        $("device-form").reset();
        $("device-retention").value = "30";
        $("device-active").checked = true;
        if ($("device-submit-btn")) $("device-submit-btn").textContent = "Lưu thiết bị";
        if ($("device-reset")) $("device-reset").textContent = "Đóng";
        if (closeForm) $("device-form").hidden = true;
    }

    $("toggle-device-form")?.addEventListener("click", () => {
        const form = $("device-form");
        if (!form) return;
        if (form.hidden) {
            resetDeviceForm(false);
            form.hidden = false;
            form.scrollIntoView({ behavior: "smooth", block: "nearest" });
        } else {
            resetDeviceForm(true);
        }
    });

    $("device-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        try {
            const id = $("device-id").value;
            const payload = {
                classroomId: Number($("device-classroom").value),
                name: $("device-name").value,
                recorderKey: $("device-recorder").value,
                channelKey: $("device-channel").value,
                retentionDays: Number($("device-retention").value),
                isActive: $("device-active").checked
            };
            await api(id ? `/api/camera/devices/${id}` : "/api/camera/devices", {
                method: id ? "PUT" : "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify(payload)
            });
            resetDeviceForm(true);
            showFeedback("Đã lưu cấu hình thiết bị camera NVR.");
            await refreshAll();
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));

    $("device-reset").addEventListener("click", () => resetDeviceForm(true));

    $("request-list").addEventListener("click", (e) => {
        const btn = e.target.closest("[data-open-request]");
        if (!btn) return;
        loadDetail(Number(btn.dataset.openRequest), true).catch((err) => showFeedback(err.message, true));
    });

    document.addEventListener("kms:camera-notice-read", event => {
        if (state.workspace) state.workspace.unreadNoticeCount = event.detail;
        renderNoticeCount(event.detail);
    });

    document.addEventListener("kms:open-camera-request", event => {
        loadDetail(event.detail, true).catch(err => showFeedback(err.message, true));
    });

    $("detail-panel").addEventListener("close", () => {
        state.selectedId = null;
        const url = new URL(location.href);
        url.searchParams.delete("request");
        if (url.href !== location.href) history.replaceState(null, "", url);
        if (state.workspace) renderRequests(state.workspace.requests);
    });
    document.addEventListener("click", event => {
        const link = event.target.closest("[data-view-video]");
        if (link) readCameraNotices({ requestId: Number(link.dataset.viewVideo) }).catch(() => {});
    });

    $("device-list").addEventListener("click", (e) => {
        const btn = e.target.closest("[data-edit-device]");
        if (!btn || !state.workspace) return;
        const dev = state.workspace.cameras.find((c) => c.id === Number(btn.dataset.editDevice));
        if (!dev) return;
        $("device-id").value = dev.id;
        $("device-classroom").value = dev.classroomId;
        $("device-name").value = dev.name;
        $("device-recorder").value = dev.recorderKey;
        $("device-channel").value = dev.channelKey;
        $("device-retention").value = dev.retentionDays;
        $("device-active").checked = dev.isActive;
        if ($("device-submit-btn")) $("device-submit-btn").textContent = "Cập nhật thiết bị";
        if ($("device-reset")) $("device-reset").textContent = "Hủy sửa";
        $("device-form").hidden = false;
        $("device-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
    });

    refreshAll().catch((err) => showFeedback(err.message, true));
})();
