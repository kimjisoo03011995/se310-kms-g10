(() => {
    const token = document.querySelector('meta[name="health-token"]')?.content ?? "";

    const state = {
        overview: null,
        filteredStudents: [],
        selectedStudentId: null,
        profile: null,
        studentAlerts: null,
        chart: null,
        activeSeriesKey: "WeightForAge",
        chartZoomed: true,
        chartInstance: null,
        alertQueue: null
    };

    const $ = (id) => document.getElementById(id);

    const indicatorShortLabels = {
        WeightForAge: "WFA",
        HeightForAge: "HFA",
        WeightForHeight: "WFH",
        BodyMassIndexForAge: "BMI/Tuổi"
    };

    const severeCategories = new Set([
        "SevereUnderweight", "SevereStunting", "SevereWasting", "SevereThinness", "Obesity"
    ]);

    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text ?? "";
        return div.innerHTML;
    }

    const fullLocalDate = new Intl.DateTimeFormat("vi-VN", {
        timeZone: "Asia/Ho_Chi_Minh", dateStyle: "full"
    });

    function fmtFullDate(isoDate) {
        if (!isoDate) return "—";
        const text = fullLocalDate.format(new Date(`${isoDate}T12:00:00Z`));
        return text ? text.charAt(0).toUpperCase() + text.slice(1) : text;
    }

    function fmtDate(isoDate) {
        if (!isoDate) return "—";
        const parts = String(isoDate).split("-");
        if (parts.length !== 3) return isoDate;
        return `${parts[2]}/${parts[1]}/${parts[0]}`;
    }

    function fmtDateTime(iso) {
        if (!iso) return "—";
        const normalized = /(?:Z|[+-]\d{2}:\d{2})$/.test(String(iso)) ? iso : `${iso}Z`;
        const d = new Date(normalized);
        const day = d.toLocaleDateString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" });
        const time = d.toLocaleTimeString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", hour: "2-digit", minute: "2-digit", hour12: false });
        return `${day} · ${time}`;
    }

    function fmtSex(sex) {
        return sex === "Male" ? "Nam" : sex === "Female" ? "Nữ" : (sex ?? "—");
    }

    function fmtMethod(method) {
        return method === "RecumbentLength" ? "Đo nằm" : "Đo đứng";
    }

    function badgeClassForCategory(category, isAlert) {
        if (!isAlert) return "badge-normal";
        return severeCategories.has(category) ? "badge-danger" : "badge-warn";
    }

    function showFeedback(message, isError = false) {
        const el = $("feedback");
        el.textContent = message || "";
        el.dataset.error = String(Boolean(isError));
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

    function canManage() {
        return Boolean(state.overview?.roles?.canManageHealthRecords);
    }

    function canViewAlerts() {
        return Boolean(state.overview?.roles?.canViewSchoolAlerts);
    }

    function renderRoleAndHeader(overview) {
        const roles = overview.roles;
        const roleLabel = $("role-label");
        const serverRole = roleLabel?.dataset.serverRole?.trim();
        const labels = [];
        if (roles.isHealthStaff) labels.push("Y tế & dinh dưỡng");
        if (roles.isManagement) labels.push("Ban giám hiệu");
        if (roles.isAssignedTeacher) labels.push(serverRole || "Giáo viên");
        if (roles.isGuardian) labels.push("Phụ huynh");
        const roleText = serverRole || (labels.length > 0 ? labels.join(" · ") : "Tài khoản");

        roleLabel.textContent = roleText;
        roleLabel.hidden = false;

        $("workspace-date").textContent = fmtFullDate(overview.today);

        if (roles.canManageHealthRecords) {
            $("workspace-description").textContent =
                "Quản lý hồ sơ khám, dị ứng, tiêm chủng, đo tăng trưởng chuẩn WHO-2006 / WHO-2007 và xác minh cảnh báo toàn trường.";
        } else if (roles.isManagement) {
            $("workspace-description").textContent =
                "Xem hồ sơ sức khỏe và theo dõi cảnh báo tăng trưởng của học sinh toàn trường.";
        } else if (roles.isAssignedTeacher) {
            $("workspace-description").textContent =
                "Chế độ xem hồ sơ sức khỏe, dị ứng và biểu đồ tăng trưởng WHO của học sinh thuộc lớp bạn đang phụ trách.";
        } else if (roles.isGuardian) {
            $("workspace-description").textContent =
                "Khai báo dị ứng cho con và theo dõi lịch sử khám, tiêm chủng, tăng trưởng.";
        }

        // Default date inputs to today
        for (const id of ["growth-date", "exam-date", "vaccination-date"]) {
            const input = $(id);
            if (input && !input.value) {
                input.value = overview.today;
            }
            if (input) input.max = overview.today;
        }

        // Toggle staff-only chrome
        $("staff-stats").hidden = !roles.canViewSchoolAlerts;
        $("alerts-queue-panel").hidden = !roles.canViewSchoolAlerts;
        $("nav-alerts").hidden = !roles.canViewSchoolAlerts;
        $("who-seed-warning").hidden = !(roles.canViewSchoolAlerts && overview.hasWhoReferences === false);

        // Staff write forms stay collapsed by default; revealed via + Thêm or Sửa
        $("growth-form").hidden = true;
        $("exam-form").hidden = true;
        $("allergy-form").hidden = true;
        $("vaccination-form").hidden = true;
        document.querySelectorAll(".staff-toggle-btn").forEach((el) => {
            el.hidden = !roles.canManageHealthRecords;
        });
        document.querySelectorAll(".staff-only-col").forEach((el) => {
            el.hidden = !roles.canManageHealthRecords;
        });

        if (roles.canViewSchoolAlerts) {
            const pending = overview.pendingAlertCount ?? 0;
            const issues = overview.pendingReferenceIssueCount ?? 0;
            $("stat-students").textContent = String(overview.students.length);
            $("stat-pending-alerts").textContent = String(pending);
            $("stat-ref-issues").textContent = String(issues);
            $("stat-who-status").textContent = overview.hasWhoReferences ? "WHO-2006 / 2007" : "Chưa nạp";

            const badge = $("nav-alerts-badge");
            const totalPending = pending + issues;
            badge.textContent = String(totalPending);
            badge.hidden = totalPending <= 0;
        }
    }

    function populateFilters(overview) {
        const roles = overview.roles;
        const isPureGuardian = roles.isGuardian && !roles.canViewHealthDashboard && !roles.isAssignedTeacher;

        $("staff-filters").hidden = isPureGuardian;
        $("child-pills").hidden = !isPureGuardian;

        if (!isPureGuardian) {
            const ageWrap = $("age-group-filter-wrap");
            const ageSelect = $("filter-age-group");
            const hasAgeGroups = roles.canViewHealthDashboard && overview.ageGroups.length > 0;
            ageWrap.hidden = !hasAgeGroups;
            if (hasAgeGroups) {
                const prev = ageSelect.value;
                ageSelect.innerHTML = `<option value="">Tất cả khối tuổi</option>` +
                    overview.ageGroups.map((g) => `<option value="${g.id}">${escapeHtml(g.name)} (${g.minimumCompletedMonths}–${g.maximumCompletedMonths}t)</option>`).join("");
                ageSelect.value = prev;
            }

            const classWrap = $("classroom-filter-wrap");
            const hasMultipleClassrooms = overview.classrooms.length > 1;
            classWrap.hidden = !hasMultipleClassrooms;

            const ctxBadge = $("subnav-health-context");
            if (ctxBadge) {
                if (overview.classrooms.length === 1) {
                    ctxBadge.textContent = `Lớp: ${overview.classrooms[0].name}`;
                    ctxBadge.hidden = false;
                } else if (overview.students.length > 0) {
                    ctxBadge.textContent = `${overview.students.length} học sinh`;
                    ctxBadge.hidden = false;
                } else {
                    ctxBadge.hidden = true;
                }
            }

            $("search-filter-wrap").hidden = overview.students.length <= 5;
        } else {
            const ctxBadge = $("subnav-health-context");
            if (ctxBadge) ctxBadge.hidden = true;
        }

        applyStudentFilters();
    }

    function applyStudentFilters() {
        const overview = state.overview;
        if (!overview) return;

        const roles = overview.roles;
        const isPureGuardian = roles.isGuardian && !roles.canViewHealthDashboard && !roles.isAssignedTeacher;
        const ageGroupId = Number($("filter-age-group").value || 0);
        const classSelect = $("filter-classroom");
        const selected = classSelect.value;
        const classrooms = overview.classrooms.filter(c => !ageGroupId || c.ageGroupId === ageGroupId);
        classSelect.innerHTML = `<option value="">Tất cả lớp</option>` +
            classrooms.map(c => `<option value="${c.id}">${escapeHtml(c.name)} (${escapeHtml(c.code)})</option>`).join("");
        classSelect.value = classrooms.some(c => String(c.id) === selected) ? selected : "";
        const classroomId = Number($("filter-classroom").value || 0);
        const query = ($("filter-search").value || "").trim().toLowerCase();

        const filtered = overview.students.filter((s) => {
            if (!isPureGuardian && ageGroupId && s.ageGroupId !== ageGroupId) return false;
            if (!isPureGuardian && classroomId && s.classroomId !== classroomId) return false;
            if (!isPureGuardian && query) {
                const hay = `${s.fullName} ${s.code} ${s.classroomName ?? ""}`.toLowerCase();
                if (!hay.includes(query)) return false;
            }
            return true;
        });

        state.filteredStudents = filtered;
        if (roles.canViewSchoolAlerts) {
            $("stat-students").textContent = String(filtered.length);
        }

        const hasAny = filtered.length > 0;
        const hasOverviewStudents = (overview.students || []).length > 0;
        $("no-students-note").hidden = hasAny;
        if (!isPureGuardian) {
            $("staff-filters").hidden = !hasOverviewStudents;
        }
        const subnav = $("health-subnav");
        if (subnav) subnav.hidden = !hasAny && !canViewAlerts();
        const selectorPanel = $("student-selector-panel");
        if (selectorPanel) {
            selectorPanel.hidden = isPureGuardian && overview.students.length === 1;
        }

        if (!hasAny) {
            state.selectedStudentId = null;
            $("student-select").innerHTML = "";
            $("child-pills").innerHTML = "";
            hideStudentPanels();
            return;
        }

        if (!filtered.some((s) => s.id === state.selectedStudentId)) {
            state.selectedStudentId = filtered[0].id;
        }

        if (isPureGuardian) {
            $("student-pager").hidden = true;
            $("child-pills").innerHTML = filtered.map((s) => `
                <button type="button" class="child-pill" data-student-id="${s.id}"
                    aria-pressed="${s.id === state.selectedStudentId ? "true" : "false"}">
                    <strong>${escapeHtml(s.fullName)}</strong>
                    <small>${escapeHtml(s.classroomName || "Chưa xếp lớp")} · ${s.completedMonths} tháng</small>
                </button>`).join("");
        } else {
            const select = $("student-select");
            const showClassInOption = overview.classrooms.length > 1;
            select.innerHTML = filtered.map((s) => {
                const cls = showClassInOption && s.classroomName ? ` · ${s.classroomName}` : "";
                const allergyTag = s.allergyCount > 0 ? ` · ${s.allergyCount} dị ứng` : "";
                return `<option value="${s.id}">${escapeHtml(s.fullName)}${escapeHtml(cls)} · ${s.completedMonths} tháng${escapeHtml(allergyTag)}</option>`;
            }).join("");
            select.value = String(state.selectedStudentId);
            updateStudentPager();
        }
    }

    function updateStudentPager() {
        const pager = $("student-pager");
        if (!pager) return;
        const list = state.filteredStudents;
        const idx = list.findIndex((s) => s.id === state.selectedStudentId);
        const show = list.length > 1 && idx >= 0;
        pager.hidden = !show;
        if (!show) return;
        $("student-pager-index").textContent = `${idx + 1} / ${list.length}`;
        $("student-prev").disabled = idx <= 0;
        $("student-next").disabled = idx >= list.length - 1;
    }

    function hideStudentPanels() {
        $("student-banner").hidden = true;
        $("growth-chart-panel").hidden = true;
        $("growth-records-panel").hidden = true;
        $("clinical-grid").hidden = true;
    }

    async function loadSelectedStudent(resetForms = true) {
        if (!state.selectedStudentId) {
            hideStudentPanels();
            return;
        }
        if (resetForms) {
            resetGrowthForm();
            resetExamForm();
            resetAllergyForm();
            resetVaccinationForm();
            $("growth-eval-result").hidden = true;
        }

        const id = state.selectedStudentId;
        const [profile, alerts, chart] = await Promise.all([
            api(`/api/care/health/students/${id}`),
            api(`/api/care/health/students/${id}/alerts`),
            api(`/api/care/health/students/${id}/chart`)
        ]);
        if (state.selectedStudentId !== id) return;

        state.profile = profile;
        state.studentAlerts = alerts;
        state.chart = chart;
        $("chart-title").textContent = "Biểu đồ tăng trưởng WHO · " + profile.studentName;
        $("growth-form-student").textContent = profile.studentName;

        // Pick sensible default series tab based on child's age if current tab doesn't fit and has no points
        const currentSeries = chart.series.find((s) => s.seriesKey === state.activeSeriesKey);
        const currentSeriesHasPoints = Boolean(currentSeries?.dataPoints?.length);
        if (!currentSeriesHasPoints) {
            if ((state.activeSeriesKey === "WeightForLength" || state.activeSeriesKey === "WeightForHeight") && chart.currentAge.completedMonths >= 61) {
                state.activeSeriesKey = "BodyMassIndexForAge";
            } else if (state.activeSeriesKey === "BodyMassIndexForAge" && chart.currentAge.completedMonths <= 60) {
                state.activeSeriesKey = chart.currentAge.completedMonths < 24 ? "WeightForLength" : "WeightForHeight";
            } else if (state.activeSeriesKey === "WeightForLength" && chart.currentAge.completedMonths >= 24 && chart.currentAge.completedMonths <= 60) {
                state.activeSeriesKey = "WeightForHeight";
            } else if (state.activeSeriesKey === "WeightForHeight" && chart.currentAge.completedMonths < 24) {
                state.activeSeriesKey = "WeightForLength";
            }
        }

        renderStudentBanner();
        renderGrowthChart();
        renderGrowthTable();
        renderClinicalLists();

        $("student-banner").hidden = false;
        $("growth-chart-panel").hidden = false;
        $("growth-records-panel").hidden = false;
        $("clinical-grid").hidden = false;
    }

    function renderStudentBanner() {
        const p = state.profile;
        const chart = state.chart;
        const alerts = state.studentAlerts;
        const overviewItem = state.overview?.students?.find((x) => x.id === p.studentId);

        $("student-banner-name").textContent = p.studentName;
        const codeEl = $("student-banner-code");
        if (codeEl) {
            codeEl.textContent = p.studentCode || "";
            codeEl.hidden = !p.studentCode;
        }

        const className = overviewItem?.classroomName;
        const ageGroup = overviewItem?.ageGroupName;
        const showAgeGroup = className && ageGroup && !className.toLowerCase().includes(ageGroup.replace(/\s*demo$/i, "").trim().toLowerCase());
        const classText = className ? `Lớp ${showAgeGroup ? `${className} (${ageGroup})` : className}` : "Chưa xếp lớp";
        $("student-banner-meta").textContent =
            `${fmtSex(p.sex)} · ${chart.currentAge.completedMonths} tháng ${chart.currentAge.remainingDays} ngày (sinh ${fmtDate(p.dateOfBirth)}) · ${classText}`;

        const pendingStudentAlerts = (alerts?.growthAlerts || [])
            .filter((x) => x.needsHealthStaffVerification)
            .slice()
            .sort((a, b) => {
                const aSev = severeCategories.has(a.alertCategory) ? 0 : 1;
                const bSev = severeCategories.has(b.alertCategory) ? 0 : 1;
                if (aSev !== bSev) return aSev - bSev;
                return Math.abs(Number(b.zScore || 0)) - Math.abs(Number(a.zScore || 0));
            });

        const badges = [];
        if (pendingStudentAlerts.length > 0) {
            badges.push(`<span class="badge badge-danger">⚠ ${pendingStudentAlerts.length} cảnh báo tăng trưởng</span>`);
        }
        if (p.allergies.length > 0) {
            badges.push(`<span class="badge badge-warn">⚠ ${p.allergies.length} dị ứng</span>`);
        }
        badges.push(`<span class="badge badge-who">${escapeHtml(chart.activeReferenceVersion)}</span>`);
        $("student-banner-badges").innerHTML = badges.join("");

        const allergyEl = $("student-allergy-banner");
        if (p.allergies.length > 0) {
            const chips = p.allergies
                .map((a) => `<span class="callout-chip">${escapeHtml(a.allergen)}</span>`)
                .join("");
            allergyEl.innerHTML = `
                <div class="callout-head">
                    <strong>⚠ Dị ứng cần lưu ý (${p.allergies.length})</strong>
                    <a href="#allergy-panel" class="callout-link">Xem hướng dẫn xử trí ↓</a>
                </div>
                <div class="callout-chips">${chips}</div>`;
            allergyEl.hidden = false;
        } else {
            allergyEl.hidden = true;
        }

        const alertEl = $("student-alert-banner");
        if (pendingStudentAlerts.length > 0) {
            const itemsHtml = pendingStudentAlerts.slice(0, 3).map((item) => {
                const cls = badgeClassForCategory(item.alertCategory, true);
                const shortName = indicatorShortLabels[item.indicator] || item.indicator;
                return `<li>
                    <span class="badge ${cls}">${escapeHtml(item.alertLabel)}</span>
                    <span>${escapeHtml(shortName)}: Z = ${Number(item.zScore).toFixed(2)}</span>
                    <span class="alert-meta-note">· đo ${fmtDate(item.measuredOn)}</span>
                </li>`;
            }).join("");
            const moreText = pendingStudentAlerts.length > 3
                ? `<div class="alert-meta-note">+ ${pendingStudentAlerts.length - 3} cảnh báo khác đang chờ xác minh</div>`
                : "";
            alertEl.innerHTML = `
                <div class="callout-head">
                    <strong>⚠ Cảnh báo tăng trưởng chờ y tế xác minh (${pendingStudentAlerts.length})</strong>
                </div>
                <ul class="alert-summary-list">${itemsHtml}</ul>
                ${moreText}`;
            alertEl.hidden = false;
        } else {
            alertEl.hidden = true;
        }

        const calloutsWrap = $("student-callouts");
        if (calloutsWrap) {
            calloutsWrap.hidden = allergyEl.hidden && alertEl.hidden;
        }
        updateStudentPager();
    }

    function isSeriesApplicableForAge(seriesKey, months, seriesObj) {
        const hasPlottablePoints = Boolean(seriesObj?.dataPoints?.some((pt) => pt.status !== "NotApplicable"));
        if (hasPlottablePoints) return true;
        if (seriesKey === "WeightForAge" || seriesKey === "HeightForAge") return true;
        if (seriesKey === "WeightForLength") return months < 24;
        if (seriesKey === "WeightForHeight") return months >= 24 && months <= 60;
        if (seriesKey === "BodyMassIndexForAge") return months >= 61;
        return true;
    }

    function renderGrowthChart() {
        const chartData = state.chart;
        if (!chartData) return;

        const months = chartData.currentAge.completedMonths;

        // Update tab active & applicability states
        document.querySelectorAll("#indicator-tabs .tab-button").forEach((btn) => {
            const key = btn.dataset.seriesKey;
            const sObj = chartData.series.find((s) => s.seriesKey === key);
            const applicable = isSeriesApplicableForAge(key, months, sObj);
            btn.setAttribute("aria-selected", key === state.activeSeriesKey ? "true" : "false");
            btn.dataset.applicable = String(applicable);
            btn.title = applicable ? "" : "Chỉ số không áp dụng cho độ tuổi hiện tại của trẻ";
        });

        const series = chartData.series.find((s) => s.seriesKey === state.activeSeriesKey) || chartData.series[0];
        if (!series) return;

        const sourcesText = series.referenceSources.length > 0
            ? series.referenceSources.map((v) => `<span class="badge badge-who">${escapeHtml(v)}</span>`).join(" ")
            : `<span class="badge badge-danger">Chưa nạp dữ liệu chuẩn WHO</span>`;

        const transitionAlert = months >= 61 && (series.seriesKey === "WeightForHeight" || series.seriesKey === "WeightForLength")
            ? `<div style="margin-top:.35rem"><strong>Lưu ý mốc 60–61 tháng:</strong> Trẻ đã đạt ${months} tháng tuổi. Từ mốc 61 tháng, bộ chuẩn WHO-2007 chuyển sang <strong>BMI theo tuổi (BMI-for-Age)</strong>.</div>`
            : months >= 61 && series.seriesKey === "BodyMassIndexForAge"
                ? `<div style="margin-top:.35rem"><strong>Chuyển đổi chuẩn WHO-2007:</strong> Trẻ từ 61 tháng tuổi dùng chỉ số BMI theo tuổi thay thế cho WFH của WHO-2006.</div>`
                : (series.seriesKey === "WeightForLength" || series.seriesKey === "WeightForHeight")
                    ? `<div style="margin-top:.35rem"><strong>Tách chuẩn theo mốc 24 tháng:</strong> Các lần đo &lt; 24 tháng dùng <strong>WFL</strong>; các lần đo 24–60 tháng dùng <strong>WFH</strong>.</div>`
                    : "";

        $("chart-reference-callout").innerHTML = `
            <div><strong>Nguồn tham chiếu:</strong> ${sourcesText}</div>
            <div style="margin-top:.35rem">${escapeHtml(series.referenceNote)}</div>
            ${transitionAlert}`;

        $("chart-transition-note").textContent = chartData.transitionSummary;

        const summaryLine = $("chart-summary-line");
        if (summaryLine) {
            const sourceLabel = series.referenceSources.length > 0 ? series.referenceSources.join(" · ") : "Chưa nạp chuẩn WHO";
            summaryLine.innerHTML = `<span>Chuẩn: <strong>${escapeHtml(sourceLabel)}</strong></span><span>·</span><span>Đơn vị: <strong>${escapeHtml(series.measurementUnit)}</strong></span><span>·</span><span>Đường xanh lá: chuẩn trung bình WHO (0SD)</span>`;
        }

        // Render badges for out-of-range / missing-reference points in this series
        const issuePoints = series.dataPoints.filter((pt) => pt.status === "OutOfReferenceRange" || pt.status === "MissingReference");
        const issuesBanner = $("chart-issues-banner");
        if (issuePoints.length > 0) {
            issuesBanner.innerHTML = issuePoints.map((pt) => {
                const cls = pt.status === "MissingReference" ? "badge-danger" : "badge-warn";
                const label = pt.status === "MissingReference" ? "Thiếu dữ liệu chuẩn WHO" : "Ngoài khoảng chuẩn WHO";
                return `<span class="badge ${cls}" title="${escapeHtml(pt.statusNote || "")}">⚠ ${fmtDate(pt.measuredOn)}: ${label}</span>`;
            }).join("");
            issuesBanner.hidden = false;
        } else {
            issuesBanner.hidden = true;
            issuesBanner.innerHTML = "";
        }

        // Destroy old Chart.js instance safely
        if (state.chartInstance) {
            state.chartInstance.destroy();
            state.chartInstance = null;
        }

        const canvas = $("who-growth-chart");
        if (typeof window.Chart !== "function") {
            showFeedback("Không tải được thư viện Chart.js cục bộ.", true);
            return;
        }

        const curvePts = series.curvePoints || [];
        const makeCurveDataset = (label, field, color, dashed, width = 1.6) => ({
            label,
            data: curvePts.map((pt) => ({
                x: Number(pt.axisDisplayValue),
                y: Number(pt[field]),
                refVersion: pt.referenceVersion
            })),
            borderColor: color,
            backgroundColor: color,
            borderWidth: width,
            borderDash: dashed ? [5, 4] : [],
            pointRadius: 0,
            pointHoverRadius: 3,
            tension: 0.25,
            fill: false
        });

        const allowedVersions = new Set((series.referenceSources || []).map((v) => String(v).toUpperCase()));
        const isStatureSeries = series.seriesKey === "WeightForLength" || series.seriesKey === "WeightForHeight";
        const plottablePoints = (series.dataPoints || []).filter((pt) => {
            if (pt.status === "NotApplicable") return false;
            if (isStatureSeries && allowedVersions.size > 0 && pt.referenceVersion) {
                return allowedVersions.has(String(pt.referenceVersion).toUpperCase());
            }
            return true;
        });

        const studentPoints = plottablePoints.map((pt) => ({
            x: Number(pt.axisDisplayValue),
            y: Number(pt.measuredValue),
            meta: pt
        }));

        const zoomBtn = $("chart-zoom-toggle");
        const canZoom = studentPoints.length > 0 && curvePts.length > 0;
        if (zoomBtn) {
            zoomBtn.hidden = !canZoom;
            zoomBtn.textContent = state.chartZoomed ? "Xem toàn dải chuẩn" : "Thu phóng theo tuổi bé";
        }

        const xScaleBounds = {};
        const yScaleBounds = {};
        if (canZoom && state.chartZoomed) {
            const xs = studentPoints.map((p) => p.x);
            const curveXs = curvePts.map((p) => Number(p.axisDisplayValue));
            const minCurveX = Math.min(...curveXs);
            const maxCurveX = Math.max(...curveXs);
            const padX = isStatureSeries ? 10 : 12;
            const stepX = 5;
            const rawMinX = Math.max(minCurveX, Math.floor(Math.min(...xs) - padX));
            const rawMaxX = Math.min(maxCurveX, Math.ceil(Math.max(...xs) + padX));
            const zMinX = Math.max(minCurveX, Math.floor(rawMinX / stepX) * stepX);
            const zMaxX = Math.min(maxCurveX, Math.ceil(rawMaxX / stepX) * stepX);
            if (zMaxX - zMinX >= 6 && (zMaxX - zMinX) < (maxCurveX - minCurveX) * 0.85) {
                xScaleBounds.min = zMinX;
                xScaleBounds.max = zMaxX;
                const visibleCurve = curvePts.filter((p) => {
                    const vx = Number(p.axisDisplayValue);
                    return vx >= zMinX && vx <= zMaxX;
                });
                const ys = [
                    ...studentPoints.map((p) => p.y),
                    ...visibleCurve.flatMap((p) => [Number(p.sd3Neg), Number(p.sd3Pos)])
                ].filter((n) => Number.isFinite(n));
                if (ys.length > 0) {
                    const minY = Math.min(...ys);
                    const maxY = Math.max(...ys);
                    const padY = Math.max(1, (maxY - minY) * 0.08);
                    yScaleBounds.suggestedMin = Math.max(0, Math.floor(minY - padY));
                    yScaleBounds.suggestedMax = Math.ceil(maxY + padY);
                }
            }
        }

        const pointColors = studentPoints.map((pt) => {
            const m = pt.meta;
            if (m.status === "OutOfReferenceRange" || m.status === "MissingReference") return "#6b7280";
            if (!m.isAlert) return "#2563eb";
            return severeCategories.has(m.alertCategory) ? "#c94a4a" : "#d9822b";
        });

        const datasets = [
            makeCurveDataset("+3SD (WHO)", "sd3Pos", "#c94a4a", true, 1.4),
            makeCurveDataset("+2SD (WHO)", "sd2Pos", "#d9822b", true, 1.4),
            makeCurveDataset("Median 0SD (WHO)", "sd0", "#2e8b57", false, 2),
            makeCurveDataset("-2SD (WHO)", "sd2Neg", "#d9822b", true, 1.4),
            makeCurveDataset("-3SD (WHO)", "sd3Neg", "#c94a4a", true, 1.4),
            {
                label: `Số đo của ${chartData.studentName}`,
                data: studentPoints,
                borderColor: "#1d4ed8",
                backgroundColor: pointColors,
                pointBackgroundColor: pointColors,
                pointBorderColor: "#ffffff",
                pointBorderWidth: 1.5,
                borderWidth: 2.5,
                pointRadius: 6,
                pointHoverRadius: 8,
                tension: 0.15,
                fill: false
            }
        ];

        const axisLabelX = series.seriesKey === "WeightForLength"
            ? "Chiều dài nằm chuẩn hóa (cm)"
            : series.seriesKey === "WeightForHeight"
                ? "Chiều cao đứng chuẩn hóa (cm)"
                : "Tuổi tròn (tháng)";
        const axisLabelY = `${series.indicatorLabel} (${series.measurementUnit})`;
        const tickFont = { family: "'Nunito Sans Variable', system-ui, sans-serif", size: 12 };

        state.chartInstance = new window.Chart(canvas.getContext("2d"), {
            type: "line",
            data: { datasets },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                interaction: { mode: "nearest", intersect: false },
                scales: {
                    x: {
                        type: "linear",
                        ...xScaleBounds,
                        title: { display: true, text: axisLabelX, color: "#355061", font: { ...tickFont, weight: "700" } },
                        ticks: { precision: 1, color: "#455d6e", font: tickFont },
                        grid: { color: "#edf3f6" }
                    },
                    y: {
                        ...yScaleBounds,
                        title: { display: true, text: axisLabelY, color: "#355061", font: { ...tickFont, weight: "700" } },
                        ticks: { color: "#455d6e", font: tickFont },
                        grid: { color: "#edf3f6" }
                    }
                },
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: { boxWidth: 16, padding: 14, color: "#355061", font: tickFont }
                    },
                    tooltip: {
                        callbacks: {
                            title(items) {
                                if (!items.length) return "";
                                const raw = items[0].raw;
                                if (raw?.meta) {
                                    const m = raw.meta;
                                    return `Ngày đo ${fmtDate(m.measuredOn)} (${m.age.completedMonths} tháng ${m.age.remainingDays} ngày)`;
                                }
                                return `${axisLabelX}: ${items[0].parsed.x} ${series.axisUnit}${raw?.refVersion ? ` (${raw.refVersion})` : ""}`;
                            },
                            label(ctx) {
                                const raw = ctx.raw;
                                if (!raw?.meta) {
                                    return `${ctx.dataset.label}: ${ctx.parsed.y} ${series.measurementUnit}`;
                                }
                                const m = raw.meta;
                                const lines = [
                                    `Giá trị đo: ${m.measuredValue} ${series.measurementUnit}`,
                                    `Nguồn chuẩn: ${m.referenceVersion} · Phương pháp: ${fmtMethod(m.statureMethod)}`
                                ];
                                if (m.zScore !== null && m.zScore !== undefined) {
                                    lines.push(`Z-score: ${Number(m.zScore).toFixed(2)} · Phân loại: ${m.alertLabel}`);
                                } else {
                                    lines.push(`Trạng thái: ${m.alertLabel}`);
                                }
                                if (m.statureConversionNote) {
                                    lines.push(`Quy đổi: ${m.statureConversionNote}`);
                                }
                                if (m.statusNote) {
                                    lines.push(m.statusNote);
                                }
                                return lines;
                            }
                        }
                    }
                }
            }
        });
    }

    function renderGrowthTable() {
        const tbody = $("growth-table-body");
        const records = state.profile?.growthRecords || [];
        const editable = canManage();

        if (records.length === 0) {
            tbody.innerHTML = `<tr><td colspan="${editable ? 7 : 6}" class="empty-row">Chưa có bản ghi đo tăng trưởng nào.</td></tr>`;
            return;
        }

        tbody.innerHTML = records.map((r) => {
            const zBadges = (r.assessments || []).map((a) => {
                const cls = badgeClassForCategory(a.alertCategory, a.isAlert);
                const shortName = indicatorShortLabels[a.indicator] || a.indicator;
                return `<span class="badge ${cls}" title="${escapeHtml(a.alertLabel)} (${escapeHtml(a.referenceVersion)})">${escapeHtml(shortName)}: Z=${Number(a.zScore).toFixed(2)} · ${escapeHtml(a.alertLabel)}</span>`;
            });
            const skipBadges = (r.skippedIndicators || []).map((s) => {
                const cls = s.status === "MissingReference" ? "badge-danger"
                    : s.status === "OutOfReferenceRange" ? "badge-warn"
                        : "badge-muted";
                const statusLabel = s.status === "MissingReference" ? "Thiếu chuẩn WHO"
                    : s.status === "OutOfReferenceRange" ? "Ngoài khoảng chuẩn"
                        : "Không áp dụng";
                const shortName = indicatorShortLabels[s.indicator] || s.indicator;
                return `<span class="badge ${cls}" title="${escapeHtml(s.reason)}">${escapeHtml(shortName)}: ${statusLabel}</span>`;
            });

            const statureLine = `<span class="stature-main">${Number(r.statureCm).toFixed(1)} cm</span>` +
                `<span class="row-detail">${fmtMethod(r.statureMethod)}${r.statureConversionNote ? ` · chuẩn hóa ${Number(r.standardizedStatureCm).toFixed(1)} cm` : ""}</span>`;
            const actionsCol = editable
                ? `<td class="col-nowrap">
                    <div class="actions table-actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-growth" data-id="${r.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-growth" data-id="${r.id}">Xóa</button>
                    </div>
                   </td>`
                : "";

            return `<tr>
                <td class="col-nowrap"><strong>${fmtDate(r.measuredOn)}</strong></td>
                <td>${escapeHtml(state.profile.studentName)}</td>
                <td class="col-nowrap">${Number(r.weightKg).toFixed(2)} kg</td>
                <td>${statureLine}</td>
                <td class="col-nowrap">${Number(r.bmi).toFixed(2)}</td>
                <td><div class="zscore-list">${zBadges.concat(skipBadges).join("")}</div></td>
                ${actionsCol}
            </tr>`;
        }).join("");
    }

    function renderClinicalLists() {
        const p = state.profile;
        const editable = canManage();

        // 1. Health examination records
        const examList = $("exam-list");
        if (!p.healthRecords.length) {
            examList.innerHTML = `<li class="empty-row">Chưa có lịch sử khám sức khỏe.</li>`;
        } else {
            examList.innerHTML = p.healthRecords.map((r) => `
                <li>
                    <div class="clinical-item-head">
                        <strong class="row-title">Khám sức khỏe</strong>
                        <span class="badge badge-who">${fmtDate(r.examinedOn)}</span>
                    </div>
                    <p class="clinical-note">${escapeHtml(r.notes)}</p>
                    <span class="clinical-meta">Ghi nhận bởi: ${escapeHtml(r.recordedByName)}</span>
                    ${editable ? `<div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-exam" data-id="${r.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-exam" data-id="${r.id}">Xóa</button>
                    </div>` : ""}
                </li>`).join("");
        }

        // 2. Allergies
        const allergyList = $("allergy-list");
        const allergyToggle = $("toggle-allergy-form");
        allergyToggle.hidden = !(p.canDeclareAllergies || editable);
        allergyToggle.textContent = p.canDeclareAllergies ? "+ Khai báo" : "+ Ghi nhận";
        if (!p.allergies.length) {
            allergyList.innerHTML = `<li class="empty-row">Chưa có thông tin dị ứng được ghi nhận cho trẻ.</li>`;
        } else {
            allergyList.innerHTML = p.allergies.map((a) => `
                <li class="allergy-item-card">
                    <div class="clinical-item-head">
                        <strong class="row-title"><span class="badge badge-warn">⚠</span> ${escapeHtml(a.allergen)}</strong>
                    </div>
                    <p class="clinical-note">${escapeHtml(a.instructions || "Chưa có hướng dẫn xử trí cụ thể.")}</p>
                    ${a.recordedByName ? `<span class="clinical-meta">Ghi nhận bởi: ${escapeHtml(a.recordedByName)}</span>` : ""}
                    ${a.canEdit ? `<div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-allergy" data-id="${a.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-allergy" data-id="${a.id}">Xóa</button>
                    </div>` : ""}
                </li>`).join("");
        }

        // 3. Vaccinations
        const vacList = $("vaccination-list");
        if (!p.vaccinations.length) {
            vacList.innerHTML = `<li class="empty-row">Chưa có lịch sử tiêm chủng.</li>`;
        } else {
            vacList.innerHTML = p.vaccinations.map((v) => `
                <li>
                    <div class="clinical-item-head">
                        <strong class="row-title">${escapeHtml(v.vaccine)} · Mũi ${v.doseNumber}</strong>
                        <span class="badge badge-normal">${fmtDate(v.givenOn)}</span>
                    </div>
                    <span class="clinical-meta">Ghi nhận bởi: ${escapeHtml(v.recordedByName)}</span>
                    ${editable ? `<div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-vac" data-id="${v.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-vac" data-id="${v.id}">Xóa</button>
                    </div>` : ""}
                </li>`).join("");
        }
    }

    async function loadAlertQueue() {
        if (!canViewAlerts()) return;
        const includeVerified = $("alerts-include-verified").checked;
        const classroomId = $("filter-classroom").value;
        const ageGroupId = $("filter-age-group").value;
        const params = new URLSearchParams();
        if (includeVerified) params.set("includeVerified", "true");
        if (classroomId) params.set("classroomId", classroomId);
        if (ageGroupId) params.set("ageGroupId", ageGroupId);

        const queue = await api(`/api/care/health/alerts?${params.toString()}`);
        state.alertQueue = queue;

        $("stat-pending-alerts").textContent = String(queue.pendingAlertCount);
        $("stat-ref-issues").textContent = String(queue.pendingReferenceIssueCount);
        const badge = $("nav-alerts-badge");
        const totalPending = queue.pendingAlertCount + queue.pendingReferenceIssueCount;
        badge.textContent = String(totalPending);
        badge.hidden = totalPending <= 0;

        renderAlertQueue(queue);
    }

    function groupAlertsByStudent(items, renderItem) {
        const groups = new Map();
        for (const item of items) {
            if (!groups.has(item.studentId)) groups.set(item.studentId, []);
            groups.get(item.studentId).push(item);
        }
        return Array.from(groups.values(), (group) => {
            const child = group[0];
            const pending = group.filter((item) => !item.isVerified).length;
            const classroom = child.classroomName ? " · " + escapeHtml(child.classroomName) : "";
            return `<li><details class="student-alert-group" ${groups.size === 1 ? "open" : ""}>
                <summary>${escapeHtml(child.studentName)}${classroom}
                    <span class="badge ${pending ? "badge-warn" : "badge-normal"}">${pending ? pending + " chờ xác minh" : "Đã xác minh"} · ${group.length} mục</span>
                </summary>
                <p class="row-detail"><a href="#student-banner" data-jump-student="${child.studentId}">Xem hồ sơ ${escapeHtml(child.studentCode)}</a></p>
                <ul>${group.map(renderItem).join("")}</ul>
            </details></li>`;
        }).join("");
    }

    function renderAlertQueue(queue) {
        const list = $("growth-alerts-queue");
        if (!queue.growthAlerts.length) {
            list.innerHTML = `<li class="empty-row">Không có cảnh báo tăng trưởng nào đang chờ xác minh.</li>`;
        } else {
            list.innerHTML = groupAlertsByStudent(queue.growthAlerts, (item) => {
                const cls = badgeClassForCategory(item.alertCategory, true);
                const statusHtml = item.isVerified
                    ? `<span class="badge badge-normal">Đã xác minh (${escapeHtml(item.verificationOutcome)}) · ${escapeHtml(item.verifiedByName || "")} lúc ${fmtDateTime(item.verifiedAtUtc)}</span>`
                    : `<span class="badge badge-warn">Chờ nhân viên y tế xác minh</span>`;
                const verifyForm = !item.isVerified && canManage() ? `
                    <form class="verify-row" data-verify-record="${item.growthRecordId}" data-verify-indicator="${escapeHtml(item.indicator)}">
                        <select name="resolutionStatus" aria-label="Kết quả xác minh">
                            <option value="Verified">Đã xác minh &amp; theo dõi</option>
                            <option value="Resolved">Đã xử lý / phối hợp</option>
                            <option value="FalsePositive">Đo nhầm / không bất thường</option>
                        </select>
                        <input type="text" name="resolutionNote" maxlength="1000" placeholder="Ghi chú xác minh (tùy chọn)...">
                        <label class="checkbox-label">
                            <input type="checkbox" name="createFollowUp"> Lưu vào lịch sử khám
                        </label>
                        <button type="submit" class="button button-sm">Xác nhận đã xem xét</button>
                    </form>` : "";

                return `<li class="alert-queue-card">
                    <div class="clinical-item-head">
                        <div>
                            <span class="row-detail">Ngày đo ${fmtDate(item.measuredOn)} · ${escapeHtml(item.indicatorLabel)} · Nguồn ${escapeHtml(item.referenceVersion)}</span>
                        </div>
                        <div class="badge-group">
                            <span class="badge ${cls}">Z = ${Number(item.zScore).toFixed(2)} · ${escapeHtml(item.alertLabel)}</span>
                            ${statusHtml}
                        </div>
                    </div>
                    ${verifyForm}
                </li>`;
            });
        }

        const issueList = $("ref-issues-queue");
        if (!queue.referenceIssues.length) {
            issueList.innerHTML = `<li class="empty-row">Không có bản ghi nào bị thiếu hoặc ngoài khoảng chuẩn WHO.</li>`;
        } else {
            issueList.innerHTML = groupAlertsByStudent(queue.referenceIssues, (item) => {
                const isMissing = item.issueStatus === "MissingReference";
                const cls = isMissing ? "badge-danger" : "badge-warn";
                const label = isMissing ? "Thiếu dòng tham chiếu WHO" : "Ngoài khoảng trục WHO";
                const verifyForm = !item.isVerified && canManage() ? `
                    <form class="verify-row" data-verify-record="${item.growthRecordId}" data-verify-indicator="${escapeHtml(item.indicator)}">
                        <select name="resolutionStatus" aria-label="Kết quả xác minh">
                            <option value="Verified">Đã kiểm tra &amp; xác minh</option>
                            <option value="Resolved">Đã xử lý dữ liệu</option>
                            <option value="FalsePositive">Sai số đo, đã ghi nhận</option>
                        </select>
                        <input type="text" name="resolutionNote" maxlength="1000" placeholder="Ghi chú xử lý...">
                        <label class="checkbox-label">
                            <input type="checkbox" name="createFollowUp"> Lưu vào lịch sử khám
                        </label>
                        <button type="submit" class="button button-sm">Xác nhận đã xem xét</button>
                    </form>` : item.isVerified
                    ? `<span class="badge badge-normal">Đã xác minh (${escapeHtml(item.verificationOutcome)}) · ${escapeHtml(item.verifiedByName || "")}</span>`
                    : "";

                return `<li class="alert-queue-card">
                    <div class="clinical-item-head">
                        <div>
                            <span class="row-detail">Ngày đo ${fmtDate(item.measuredOn)} · ${escapeHtml(item.indicatorLabel)} · Ghi nhận lúc ${fmtDateTime(item.occurredAtUtc)}</span>
                        </div>
                        <span class="badge ${cls}">${label}</span>
                    </div>
                    ${verifyForm}
                </li>`;
            });
        }
    }

    function renderGrowthEvalResult(evalRes) {
        const box = $("growth-eval-result");
        const hasAlert = evalRes.assessments.some((a) => a.isAlert) ||
            evalRes.skippedIndicators.some((s) => s.status !== "NotApplicable");
        box.dataset.hasAlert = String(hasAlert);

        const assessmentText = evalRes.assessments.map((a) =>
            `<span class="badge ${badgeClassForCategory(a.alertCategory, a.isAlert)}">${escapeHtml(indicatorShortLabels[a.indicator] || a.indicator)}: Z = ${Number(a.zScore).toFixed(2)} (${escapeHtml(a.alertLabel)})</span>`).join(" ");
        const skippedText = evalRes.skippedIndicators.map((s) =>
            `<div class="row-detail">• <strong>${escapeHtml(indicatorShortLabels[s.indicator] || s.indicator)} [${escapeHtml(s.status)}]:</strong> ${escapeHtml(s.reason)}</div>`).join("");
        const convText = evalRes.statureConversionNote
            ? `<div class="row-detail">• ${escapeHtml(evalRes.statureConversionNote)}</div>`
            : "";

        box.innerHTML = `
            <div><strong>Kết quả tính toán WHO (${escapeHtml(evalRes.referenceVersion)}):</strong> ${escapeHtml(evalRes.transitionNote)}</div>
            <div class="zscore-list" style="margin-top:.4rem">${assessmentText}</div>
            ${convText}
            ${skippedText}`;
        box.hidden = false;
    }

    // Form reset helpers (also collapse forms cleanly)
    function resetGrowthForm(closeForm = true) {
        $("growth-edit-id").value = "";
        $("growth-form-title").textContent = "Ghi nhận lần đo mới";
        $("growth-submit-btn").textContent = "Lưu lần đo & tính Z-score";
        $("growth-cancel-btn").hidden = false;
        $("growth-cancel-btn").textContent = "Đóng";
        if (state.overview?.today) $("growth-date").value = state.overview.today;
        $("growth-weight").value = "";
        $("growth-stature").value = "";
        const months = state.chart?.currentAge?.completedMonths ?? 36;
        $("growth-method").value = months < 24 ? "RecumbentLength" : "StandingHeight";
        if (closeForm) $("growth-form").hidden = true;
    }

    function resetExamForm(closeForm = true) {
        $("exam-edit-id").value = "";
        $("exam-submit-btn").textContent = "Lưu lần khám";
        $("exam-cancel-btn").textContent = "Đóng";
        if (state.overview?.today) $("exam-date").value = state.overview.today;
        $("exam-notes").value = "";
        $("exam-flag-alert").checked = false;
        if (closeForm) $("exam-form").hidden = true;
    }

    function resetAllergyForm(closeForm = true) {
        $("allergy-edit-id").value = "";
        $("allergy-submit-btn").textContent = "Lưu dị ứng";
        $("allergy-cancel-btn").textContent = "Đóng";
        $("allergy-name").value = "";
        $("allergy-instructions").value = "";
        if (closeForm) $("allergy-form").hidden = true;
    }

    function resetVaccinationForm(closeForm = true) {
        $("vaccination-edit-id").value = "";
        $("vaccination-submit-btn").textContent = "Lưu mũi tiêm";
        $("vaccination-cancel-btn").textContent = "Đóng";
        $("vaccination-name").value = "";
        $("vaccination-dose").value = "1";
        if (state.overview?.today) $("vaccination-date").value = state.overview.today;
        if (closeForm) $("vaccination-form").hidden = true;
    }

    function bindFormToggle(toggleId, formId, resetFn) {
        const btn = $(toggleId);
        if (!btn) return;
        btn.addEventListener("click", () => {
            const form = $(formId);
            if (!form) return;
            const willOpen = form.hidden;
            if (willOpen) {
                resetFn(false);
                form.hidden = false;
                form.scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else {
                resetFn(true);
            }
        });
    }
    bindFormToggle("toggle-growth-form", "growth-form", resetGrowthForm);
    bindFormToggle("toggle-exam-form", "exam-form", resetExamForm);
    bindFormToggle("toggle-allergy-form", "allergy-form", resetAllergyForm);
    bindFormToggle("toggle-vaccination-form", "vaccination-form", resetVaccinationForm);

    async function loadAll(keepStudent = true) {
        showFeedback("");
        const prevStudentId = keepStudent ? state.selectedStudentId : null;
        const overview = await api("/api/care/health/overview");
        state.overview = overview;
        if (prevStudentId) state.selectedStudentId = prevStudentId;

        renderRoleAndHeader(overview);
        populateFilters(overview);
        const noticeLink = $("nav-health-notices");
        noticeLink.hidden = noticeLink.dataset.noticeCountButtonOnly !== "true" && !(overview.notifications || []).length;

        await Promise.all([
            loadSelectedStudent(true),
            loadAlertQueue()
        ]);
    }

    // Event bindings
    $("refresh").addEventListener("click", () => {
        loadAll(true).catch((err) => showFeedback(err.message, true));
    });

    $("filter-age-group").addEventListener("change", () => {
        applyStudentFilters();
        Promise.all([loadSelectedStudent(true), loadAlertQueue()])
            .catch((err) => showFeedback(err.message, true));
    });

    $("filter-classroom").addEventListener("change", () => {
        applyStudentFilters();
        Promise.all([loadSelectedStudent(true), loadAlertQueue()])
            .catch((err) => showFeedback(err.message, true));
    });

    $("filter-search").addEventListener("input", () => {
        const prev = state.selectedStudentId;
        applyStudentFilters();
        if (state.selectedStudentId !== prev) {
            loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
        }
    });

    $("student-select").addEventListener("change", (e) => {
        state.selectedStudentId = Number(e.target.value);
        updateStudentPager();
        loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
    });

    function stepStudent(delta) {
        const list = state.filteredStudents;
        const idx = list.findIndex((s) => s.id === state.selectedStudentId);
        const next = list[idx + delta];
        if (!next) return;
        state.selectedStudentId = next.id;
        $("student-select").value = String(next.id);
        updateStudentPager();
        loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
    }

    $("student-prev")?.addEventListener("click", () => stepStudent(-1));
    $("student-next")?.addEventListener("click", () => stepStudent(1));

    $("child-pills").addEventListener("click", (e) => {
        const btn = e.target.closest("[data-student-id]");
        if (!btn) return;
        state.selectedStudentId = Number(btn.dataset.studentId);
        applyStudentFilters();
        loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
    });

    $("indicator-tabs").addEventListener("click", (e) => {
        const btn = e.target.closest("[data-series-key]");
        if (!btn) return;
        state.activeSeriesKey = btn.dataset.seriesKey;
        renderGrowthChart();
    });

    $("chart-zoom-toggle")?.addEventListener("click", () => {
        state.chartZoomed = !state.chartZoomed;
        renderGrowthChart();
    });

    // Close WHO info popover when clicking outside or pressing Escape
    document.addEventListener("click", (e) => {
        const pop = $("who-info-popover");
        if (pop?.open && !pop.contains(e.target)) pop.open = false;
    });
    document.addEventListener("keydown", (e) => {
        const pop = $("who-info-popover");
        if (e.key === "Escape" && pop?.open) pop.open = false;
    });

    // Sync active pill state on sub-navigation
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
    updateSubnavActive();

    $("alerts-include-verified").addEventListener("change", () => {
        loadAlertQueue().catch((err) => showFeedback(err.message, true));
    });

    // Growth form submit
    $("growth-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        if (!state.selectedStudentId) return;
        const editId = $("growth-edit-id").value;
        const payload = {
            measuredOn: $("growth-date").value,
            weightKg: Number($("growth-weight").value),
            statureCm: Number($("growth-stature").value),
            statureMethod: $("growth-method").value
        };
        try {
            const evalRes = editId
                ? await api(`/api/care/health/growth/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                })
                : await api(`/api/care/health/students/${state.selectedStudentId}/growth`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
            showFeedback(editId ? "Đã cập nhật lần đo và tính lại Z-score WHO." : "Đã lưu lần đo tăng trưởng và tính Z-score WHO.");
            await Promise.all([loadSelectedStudent(true), loadAlertQueue()]);
            renderGrowthEvalResult(evalRes);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("growth-cancel-btn").addEventListener("click", () => resetGrowthForm(true));

    // Health exam form submit
    $("exam-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        if (!state.selectedStudentId) return;
        const editId = $("exam-edit-id").value;
        const payload = {
            examinedOn: $("exam-date").value,
            notes: $("exam-notes").value,
            flagAlert: $("exam-flag-alert").checked
        };
        try {
            if (editId) {
                await api(`/api/care/health/records/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã cập nhật ghi nhận khám sức khỏe.");
            } else {
                await api(`/api/care/health/students/${state.selectedStudentId}/records`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã lưu lần khám sức khỏe mới.");
            }
            await loadSelectedStudent(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("exam-cancel-btn").addEventListener("click", () => resetExamForm(true));

    // Allergy form submit
    $("allergy-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        if (!state.selectedStudentId) return;
        const editId = $("allergy-edit-id").value;
        const payload = {
            allergen: $("allergy-name").value,
            instructions: $("allergy-instructions").value
        };
        try {
            if (editId) {
                await api(`/api/care/health/allergies/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã cập nhật thông tin dị ứng.");
            } else {
                await api(`/api/care/health/students/${state.selectedStudentId}/allergies`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã thêm thông tin dị ứng và gửi thông báo lưu ý.");
            }
            await loadAll(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("allergy-cancel-btn").addEventListener("click", () => resetAllergyForm(true));

    // Vaccination form submit
    $("vaccination-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        if (!state.selectedStudentId) return;
        const editId = $("vaccination-edit-id").value;
        const payload = {
            vaccine: $("vaccination-name").value,
            doseNumber: Number($("vaccination-dose").value),
            givenOn: $("vaccination-date").value
        };
        try {
            if (editId) {
                await api(`/api/care/health/vaccinations/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã cập nhật mũi tiêm chủng.");
            } else {
                await api(`/api/care/health/students/${state.selectedStudentId}/vaccinations`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã lưu thông tin tiêm chủng.");
            }
            await loadSelectedStudent(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("vaccination-cancel-btn").addEventListener("click", () => resetVaccinationForm(true));

    // Delegated click handlers for edit/delete actions and student jump links
    document.addEventListener("click", async (e) => {
        const jump = e.target.closest("[data-jump-student]");
        if (jump) {
            const sid = Number(jump.dataset.jumpStudent);
            if (sid && state.overview?.students?.some((s) => s.id === sid)) {
                state.selectedStudentId = sid;
                $("filter-age-group").value = "";
                $("filter-classroom").value = "";
                $("filter-search").value = "";
                applyStudentFilters();
                loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
            }
            return;
        }

        const btn = e.target.closest("[data-action]");
        if (!btn) return;
        const action = btn.dataset.action;
        const id = Number(btn.dataset.id);

        try {
            if (action === "edit-growth") {
                const item = state.profile?.growthRecords?.find((x) => x.id === id);
                if (!item) return;
                $("growth-edit-id").value = String(item.id);
                $("growth-date").value = item.measuredOn;
                $("growth-weight").value = String(item.weightKg);
                $("growth-stature").value = String(item.statureCm);
                $("growth-method").value = item.statureMethod;
                $("growth-form").hidden = false;
                $("growth-form-title").textContent = `Chỉnh sửa lần đo ngày ${fmtDate(item.measuredOn)}`;
                $("growth-submit-btn").textContent = "Cập nhật & tính lại Z-score";
                $("growth-cancel-btn").textContent = "Hủy sửa";
                $("growth-cancel-btn").hidden = false;
                $("growth-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-growth") {
                if (!await window.kmsActionDialog("Bạn chắc chắn muốn xóa lần đo tăng trưởng này?", { action: "Xóa" })) return;
                await api(`/api/care/health/growth/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa bản ghi đo tăng trưởng.");
                await Promise.all([loadSelectedStudent(true), loadAlertQueue()]);
            } else if (action === "edit-exam") {
                const item = state.profile?.healthRecords?.find((x) => x.id === id);
                if (!item) return;
                $("exam-edit-id").value = String(item.id);
                $("exam-date").value = item.examinedOn;
                $("exam-notes").value = item.notes;
                $("exam-flag-alert").checked = false;
                $("exam-form").hidden = false;
                $("exam-submit-btn").textContent = "Cập nhật lần khám";
                $("exam-cancel-btn").textContent = "Hủy sửa";
                $("exam-cancel-btn").hidden = false;
                $("exam-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-exam") {
                if (!await window.kmsActionDialog("Bạn chắc chắn muốn xóa lần khám sức khỏe này?", { action: "Xóa" })) return;
                await api(`/api/care/health/records/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa bản ghi khám sức khỏe.");
                await loadSelectedStudent(true);
            } else if (action === "edit-allergy") {
                const item = state.profile?.allergies?.find((x) => x.id === id);
                if (!item) return;
                $("allergy-edit-id").value = String(item.id);
                $("allergy-name").value = item.allergen;
                $("allergy-instructions").value = item.instructions || "";
                $("allergy-form").hidden = false;
                $("allergy-submit-btn").textContent = "Cập nhật dị ứng";
                $("allergy-cancel-btn").textContent = "Hủy sửa";
                $("allergy-cancel-btn").hidden = false;
                $("allergy-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-allergy") {
                if (!await window.kmsActionDialog("Bạn chắc chắn muốn xóa thông tin dị ứng này?", { action: "Xóa" })) return;
                await api(`/api/care/health/allergies/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa thông tin dị ứng.");
                await loadAll(true);
            } else if (action === "edit-vac") {
                const item = state.profile?.vaccinations?.find((x) => x.id === id);
                if (!item) return;
                $("vaccination-edit-id").value = String(item.id);
                $("vaccination-name").value = item.vaccine;
                $("vaccination-dose").value = String(item.doseNumber);
                $("vaccination-date").value = item.givenOn;
                $("vaccination-form").hidden = false;
                $("vaccination-submit-btn").textContent = "Cập nhật mũi tiêm";
                $("vaccination-cancel-btn").textContent = "Hủy sửa";
                $("vaccination-cancel-btn").hidden = false;
                $("vaccination-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-vac") {
                if (!await window.kmsActionDialog("Bạn chắc chắn muốn xóa bản ghi tiêm chủng này?", { action: "Xóa" })) return;
                await api(`/api/care/health/vaccinations/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa bản ghi tiêm chủng.");
                await loadSelectedStudent(true);
            }
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    // Delegated submit for alert verification forms
    document.addEventListener("submit", (e) => {
        const form = e.target.closest("[data-verify-record]");
        if (!form) return;
        return window.kmsSubmitOnce(e, async () => {
            const recordId = Number(form.dataset.verifyRecord);
            const indicator = form.dataset.verifyIndicator;
            const payload = {
                indicator,
                resolutionStatus: form.querySelector('[name="resolutionStatus"]').value,
                resolutionNote: form.querySelector('[name="resolutionNote"]').value,
                createFollowUpHealthRecord: form.querySelector('[name="createFollowUp"]').checked
            };
            try {
                await api(`/api/care/health/alerts/${recordId}/verify`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã xác minh cảnh báo tăng trưởng và ghi nhận nhật ký kiểm toán.");
                await Promise.all([loadAlertQueue(), loadSelectedStudent(false)]);
            } catch (err) {
                showFeedback(err.message, true);
            }
        });
    });

    // Initial bootstrap
    const firstLoad = loadAll(false);
    async function openHealthNotice(href) {
        await firstLoad;
        const target = new URL(href, location.origin);
        const id = Number(target.searchParams.get("studentId"));
        if (!state.overview.students.some(student => student.id === id)) {
            showFeedback("Hồ sơ này không còn thuộc phạm vi theo dõi của tài khoản.", true);
            return;
        }
        state.selectedStudentId = id;
        for (const key of ["filter-age-group", "filter-classroom", "filter-search"]) $(key).value = "";
        applyStudentFilters();
        await loadSelectedStudent(true);
        const panel = $(target.hash.slice(1));
        if (panel) panel.scrollIntoView({ block: "start" });
        history.replaceState(null, "", target);
    }
    const openNotice = href => openHealthNotice(href).catch(err => showFeedback(err.message, true));
    document.addEventListener("kms:open-health-notice", event => openNotice(event.detail));
    if (new URLSearchParams(location.search).has("studentId")) openNotice(location.href);
    else firstLoad.catch(err => showFeedback(err.message, true));
})();
