(() => {
    const token = document.querySelector('meta[name="camera-token"]')?.content ?? "";
    const state = { workspace: null, selectedId: null };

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
        PendingReview: "Chờ BGH duyệt",
        Approved: "Đã duyệt",
        Rejected: "Từ chối",
        Closed: "Đã đóng biên bản",
        Queued: "Đang chờ trích xuất",
        Running: "Đang trích xuất NVR",
        Succeeded: "Đã có clip watermark",
        Failed: "Trích xuất thất bại"
    };

    function showFeedback(message, isError = false) {
        const el = $("feedback");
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

    function renderWorkspace(ws) {
        state.workspace = ws;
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

        const canSubmit = ws.students.length > 0 && ws.cameras.some((c) => c.isActive);
        $("submit-panel").hidden = !canSubmit;
        $("nav-submit").hidden = !canSubmit;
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
        renderNotices(ws.notices);
        updateSubnavActive();

        const urlReq = Number(new URLSearchParams(location.search).get("request"));
        if (!state.selectedId && urlReq && ws.requests.some((r) => r.id === urlReq)) {
            state.selectedId = urlReq;
        }
        if (state.selectedId && ws.requests.some((r) => r.id === state.selectedId)) {
            loadDetail(state.selectedId);
        }
    }

    function renderRequests(requests) {
        const list = $("request-list");
        const hint = $("requests-hint");
        if (hint) hint.hidden = !requests.length;
        if (!requests.length) {
            list.innerHTML = `<li class="empty-row">Chưa có yêu cầu trích xuất camera nào trong phạm vi của bạn.</li>`;
            return;
        }
        list.innerHTML = requests.map((r) => {
            const selected = r.id === state.selectedId ? "selected" : "";
            const exportBadge = r.exportStatus ? ` · Trích xuất: ${statusLabels[r.exportStatus] || r.exportStatus}` : "";
            return `<li class="request-row ${selected}">
                <div>
                    <strong class="row-title">${escapeHtml(r.code)} · ${escapeHtml(r.studentName)}</strong>
                    <span class="row-detail">${escapeHtml(r.classroomName)} · ${escapeHtml(r.cameraName)} · ${fmtTime(r.incidentStartsAtUtc)} – ${fmtTime(r.incidentEndsAtUtc)}${escapeHtml(exportBadge)}</span>
                    <div class="actions">
                        <button type="button" class="button button-secondary" data-open-request="${r.id}">Xem chi tiết</button>
                    </div>
                </div>
                <span class="status" data-status="${escapeHtml(r.status)}">${escapeHtml(statusLabels[r.status] || r.status)}</span>
            </li>`;
        }).join("");
    }

    function renderDevices(devices) {
        const list = $("device-list");
        if (!devices.length) {
            list.innerHTML = `<li class="empty-row">Chưa có thiết bị camera nào được cấu hình.</li>`;
            return;
        }
        list.innerHTML = devices.map((d) => `<li class="request-row">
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

    function renderNotices(notices) {
        const list = $("notice-list");
        if (!notices.length) {
            list.innerHTML = `<li class="empty-row">Chưa có thông báo mới.</li>`;
            return;
        }
        list.innerHTML = notices.map((n) => `<li>
            <strong class="row-title">${escapeHtml(n.title)}</strong>
            <span class="row-detail">${escapeHtml(n.body)} · ${fmtTime(n.createdAtUtc)}</span>
        </li>`).join("");
    }

    async function loadAudit() {
        if (!state.workspace?.roles.isManagement && !state.workspace?.roles.isTechnician) return;
        const rows = await api("/api/camera/audit");
        const list = $("audit-list");
        if (!rows.length) {
            list.innerHTML = `<li class="empty-row">Chưa có sự kiện kiểm toán.</li>`;
            return;
        }
        list.innerHTML = rows.map((e) => `<li>
            <strong class="row-title">${escapeHtml(e.action)} · ${escapeHtml(e.resourceKey)} (${escapeHtml(e.outcome)})</strong>
            <span class="row-detail">${escapeHtml(e.actorName)} · ${fmtTime(e.occurredAtUtc)}</span>
        </li>`).join("");
    }

    async function loadDetail(requestId) {
        state.selectedId = requestId;
        if (state.workspace) renderRequests(state.workspace.requests);
        const detail = await api(`/api/camera/requests/${requestId}`);
        const roles = state.workspace.roles;
        const panel = $("detail-panel");
        panel.hidden = false;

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

        const reviewFormHtml = roles.isManagement && detail.reviewStatus === "PendingReview"
            ? `<div class="sub-card">
                <h3>Thẩm định của Ban Giám Hiệu</h3>
                <div class="fields form-grid">
                    <label class="full-width">Ghi chú phê duyệt / Lý do từ chối
                        <textarea id="review-notes" rows="2" maxlength="1000" placeholder="Bắt buộc nhập khi từ chối đơn..."></textarea>
                    </label>
                    <label>Lịch hẹn xem tại trường (tùy chọn khi duyệt)
                        <input type="datetime-local" id="approve-appt-time">
                    </label>
                    <label>Địa điểm phòng giám sát
                        <input type="text" id="approve-appt-location" maxlength="150" placeholder="Phòng họp BGH · Tầng 1">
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
                ${detail.job.canViewClip
                    ? `<div style="margin-top:.75rem;">
                        <p class="panel-note">Clip chỉ mở xem nội bộ tại phòng giám sát trường (đã chèn watermark, không cấp link tải cho phụ huynh).</p>
                        <video class="clip-player" controls controlsList="nodownload" preload="metadata" src="/api/camera/requests/${detail.id}/clip"></video>
                    </div>`
                    : ""}
            </div>`
            : "";

        const appointmentsHtml = `<div class="sub-card">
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
            ${roles.isManagement && detail.reviewStatus === "Approved" && !detail.minutes
                ? `<form id="appt-form" class="fields form-grid">
                    <label>Thời gian hẹn <input type="datetime-local" id="new-appt-time" required></label>
                    <label>Địa điểm <input type="text" id="new-appt-location" maxlength="150" placeholder="Phòng giám sát trung tâm" required></label>
                    <div class="actions full-width"><button type="submit" class="button button-secondary">Tạo lịch hẹn &amp; Gửi giấy mời</button></div>
                </form>`
                : ""}
        </div>`;

        const minutesHtml = detail.minutes
            ? `<div class="sub-card">
                <h3>Biên bản làm việc (Hồ sơ đã đóng)</h3>
                <p>${escapeHtml(detail.minutes.conclusion)}</p>
                <p class="row-detail">Đóng hồ sơ lúc: ${fmtTime(detail.minutes.closedAtUtc)}</p>
                ${detail.minutes.hasSignedDocument
                    ? `<p style="margin-top:.5rem;"><a href="/api/camera/requests/${detail.id}/minutes/document" target="_blank" rel="noopener">Mở bản biên bản có chữ ký</a></p>`
                    : ""}
            </div>`
            : (roles.isManagement && detail.reviewStatus === "Approved"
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
                <div><dt>Khung giờ sự cố</dt><dd>${fmtTime(detail.incidentStartsAtUtc)} – ${fmtTime(detail.incidentEndsAtUtc)}</dd></div>
                <div><dt>Người gửi đơn</dt><dd>${escapeHtml(detail.requesterName)} · ${fmtTime(detail.requestedAtUtc)}</dd></div>
            </dl>
            <div class="sub-card">
                <h3>Mô tả sự cố</h3>
                <p>${escapeHtml(detail.reason)}</p>
                ${detail.reviewNotes ? `<p class="row-detail">Phản hồi BGH: ${escapeHtml(detail.reviewNotes)}</p>` : ""}
            </div>
            ${evidenceHtml}
            ${reviewFormHtml}
            ${jobHtml}
            ${appointmentsHtml}
            ${minutesHtml}
        </div>`;

        $("btn-approve")?.addEventListener("click", async () => {
            try {
                const apptTime = $("approve-appt-time").value;
                await api(`/api/camera/requests/${detail.id}/approve`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({
                        reviewNotes: $("review-notes").value,
                        appointmentStartsAtUtc: apptTime ? new Date(apptTime).toISOString() : null,
                        appointmentLocation: $("approve-appt-location").value || null
                    })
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

        $("appt-form")?.addEventListener("submit", async (e) => {
            e.preventDefault();
            try {
                await api(`/api/camera/requests/${detail.id}/appointments`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({
                        startsAtUtc: new Date($("new-appt-time").value).toISOString(),
                        location: $("new-appt-location").value
                    })
                });
                showFeedback("Đã tạo lịch hẹn xem tại trường và gửi giấy mời.");
                await refreshAll();
            } catch (err) { showFeedback(err.message, true); }
        });

        $("minutes-form")?.addEventListener("submit", async (e) => {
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
        });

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

    function updateEvidencePreview() {
        const input = $("request-evidence");
        const status = $("evidence-status");
        const list = $("evidence-file-list");
        const clearBtn = $("evidence-clear");
        if (!input || !status || !list) return;
        const files = Array.from(input.files || []);
        if (!files.length) {
            status.textContent = "Chưa chọn ảnh nào";
            list.innerHTML = "";
            list.hidden = true;
            if (clearBtn) clearBtn.hidden = true;
            return;
        }
        status.textContent = `Đã chọn ${files.length} ảnh`;
        if (clearBtn) clearBtn.hidden = false;
        list.innerHTML = files.map((f) => {
            const sizeKb = f.size >= 1024 * 1024
                ? `${(f.size / (1024 * 1024)).toFixed(1)} MB`
                : `${Math.max(1, Math.round(f.size / 1024))} KB`;
            return `<span class="file-chip">${escapeHtml(f.name)} (${sizeKb})</span>`;
        }).join("");
        list.hidden = false;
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
        if (!link) return;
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

    $("request-evidence")?.addEventListener("change", updateEvidencePreview);
    $("evidence-clear")?.addEventListener("click", () => {
        const input = $("request-evidence");
        if (input) input.value = "";
        updateEvidencePreview();
    });

    $("request-student").addEventListener("change", syncCamerasForStudent);
    $("refresh").addEventListener("click", () => refreshAll().catch((err) => showFeedback(err.message, true)));

    $("submit-form").addEventListener("submit", async (e) => {
        e.preventDefault();
        try {
            const form = new FormData(e.currentTarget);
            const result = await api("/api/camera/requests", { method: "POST", body: form });
            e.currentTarget.reset();
            if (state.workspace?.today) $("incident-date").value = state.workspace.today;
            updateDurationPreview();
            updateEvidencePreview();
            showFeedback(`Đã gửi yêu cầu ${result.code} đến Ban Giám Hiệu.`);
            state.selectedId = result.id;
            await refreshAll();
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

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

    $("device-form").addEventListener("submit", async (e) => {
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
    });

    $("device-reset").addEventListener("click", () => resetDeviceForm(true));

    $("request-list").addEventListener("click", (e) => {
        const btn = e.target.closest("[data-open-request]");
        if (!btn) return;
        loadDetail(Number(btn.dataset.openRequest)).catch((err) => showFeedback(err.message, true));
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
