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

    function fmtDate(isoDate) {
        if (!isoDate) return "—";
        const parts = String(isoDate).split("-");
        if (parts.length !== 3) return isoDate;
        return `${parts[2]}/${parts[1]}/${parts[0]}`;
    }

    function fmtDateTime(iso) {
        if (!iso) return "—";
        return new Date(iso).toLocaleString("vi-VN", { hour12: false });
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
        const labels = [];
        if (roles.isHealthStaff) labels.push("Nhân viên Y tế / Dinh dưỡng");
        if (roles.isManagement) labels.push("Ban Giám Hiệu");
        if (roles.isAssignedTeacher) labels.push("Giáo viên phụ trách lớp");
        if (roles.isGuardian) labels.push("Phụ huynh");
        const roleText = labels.length > 0 ? labels.join(" · ") : "Tài khoản nội bộ";

        const roleLabel = $("role-label");
        roleLabel.textContent = `Vai trò: ${roleText}`;
        roleLabel.hidden = false;

        $("workspace-date").textContent = `Hôm nay ${fmtDate(overview.today)} · ${roleText}`;

        if (roles.canManageHealthRecords) {
            $("workspace-description").textContent =
                "Quản lý hồ sơ khám, dị ứng, tiêm chủng, đo tăng trưởng chuẩn WHO-2006 / WHO-2007 và xác minh cảnh báo toàn trường.";
        } else if (roles.isAssignedTeacher) {
            $("workspace-description").textContent =
                "Chế độ xem hồ sơ sức khỏe, dị ứng và biểu đồ tăng trưởng WHO của học sinh thuộc lớp bạn đang phụ trách.";
        } else if (roles.isGuardian) {
            $("workspace-description").textContent =
                "Theo dõi lịch sử khám, dị ứng, tiêm chủng và biểu đồ tăng trưởng chuẩn WHO của con bạn.";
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

        $("growth-form").hidden = !roles.canManageHealthRecords;
        $("exam-form").hidden = !roles.canManageHealthRecords;
        $("allergy-form").hidden = !roles.canManageHealthRecords;
        $("vaccination-form").hidden = !roles.canManageHealthRecords;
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
        const isPureGuardian = roles.isGuardian && !roles.canManageHealthRecords && !roles.isAssignedTeacher;

        $("staff-filters").hidden = isPureGuardian;
        $("child-pills").hidden = !isPureGuardian;

        if (!isPureGuardian) {
            const ageWrap = $("age-group-filter-wrap");
            const ageSelect = $("filter-age-group");
            const hasAgeGroups = roles.canManageHealthRecords && overview.ageGroups.length > 0;
            ageWrap.hidden = !hasAgeGroups;
            if (hasAgeGroups) {
                const prev = ageSelect.value;
                ageSelect.innerHTML = `<option value="">Tất cả khối tuổi</option>` +
                    overview.ageGroups.map((g) => `<option value="${g.id}">${escapeHtml(g.name)} (${g.minimumCompletedMonths}–${g.maximumCompletedMonths}t)</option>`).join("");
                ageSelect.value = prev;
            }

            const classWrap = $("classroom-filter-wrap");
            const classSelect = $("filter-classroom");
            const hasClassrooms = overview.classrooms.length > 0;
            classWrap.hidden = !hasClassrooms;
            if (hasClassrooms) {
                const prev = classSelect.value;
                classSelect.innerHTML = `<option value="">Tất cả lớp</option>` +
                    overview.classrooms.map((c) => `<option value="${c.id}">${escapeHtml(c.name)} (${escapeHtml(c.code)})</option>`).join("");
                classSelect.value = prev;
            }

            $("search-filter-wrap").hidden = overview.students.length <= 5;
        }

        applyStudentFilters();
    }

    function applyStudentFilters() {
        const overview = state.overview;
        if (!overview) return;

        const roles = overview.roles;
        const isPureGuardian = roles.isGuardian && !roles.canManageHealthRecords && !roles.isAssignedTeacher;
        const ageGroupId = Number($("filter-age-group").value || 0);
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
        $("no-students-note").hidden = hasAny;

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
            $("child-pills").innerHTML = filtered.map((s) => `
                <button type="button" class="child-pill" data-student-id="${s.id}"
                    aria-pressed="${s.id === state.selectedStudentId ? "true" : "false"}">
                    <strong>${escapeHtml(s.fullName)}</strong>
                    <small>${escapeHtml(s.classroomName || "Chưa xếp lớp")} · ${s.completedMonths} tháng · ${escapeHtml(s.activeReferenceVersion)}</small>
                </button>`).join("");
        } else {
            const select = $("student-select");
            select.innerHTML = filtered.map((s) => {
                const cls = s.classroomName ? ` · ${s.classroomName}` : "";
                const allergyTag = s.allergyCount > 0 ? ` [Dị ứng: ${s.allergyCount}]` : "";
                return `<option value="${s.id}">${escapeHtml(s.fullName)} (${escapeHtml(s.code)}${escapeHtml(cls)} · ${s.completedMonths}t)${escapeHtml(allergyTag)}</option>`;
            }).join("");
            select.value = String(state.selectedStudentId);
        }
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

        state.profile = profile;
        state.studentAlerts = alerts;
        state.chart = chart;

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

        $("student-banner-name").textContent = `${p.studentName} (${p.studentCode})`;
        const classLabel = overviewItem?.classroomName
            ? `${overviewItem.classroomName}${overviewItem.ageGroupName ? ` · ${overviewItem.ageGroupName}` : ""}`
            : "Chưa xếp lớp";
        $("student-banner-meta").textContent =
            `Giới tính: ${fmtSex(p.sex)} · Ngày sinh: ${fmtDate(p.dateOfBirth)} · Tuổi hiện tại: ${chart.currentAge.completedMonths} tháng ${chart.currentAge.remainingDays} ngày · Lớp: ${classLabel}`;

        const badges = [];
        badges.push(`<span class="badge badge-who">Chuẩn áp dụng: ${escapeHtml(chart.activeReferenceVersion)}</span>`);
        if (chart.currentAge.completedMonths >= 61) {
            badges.push(`<span class="badge badge-who">Đánh giá: WFA · HFA · BMI/Tuổi</span>`);
        } else if (chart.currentAge.completedMonths < 24) {
            badges.push(`<span class="badge badge-who">Đánh giá: WFA · HFA · WFL (&lt;24t)</span>`);
        } else {
            badges.push(`<span class="badge badge-who">Đánh giá: WFA · HFA · WFH (24–60t)</span>`);
        }
        if (p.allergies.length > 0) {
            badges.push(`<span class="badge badge-warn">⚠ ${p.allergies.length} dị ứng</span>`);
        }
        const pendingStudentAlerts = (alerts?.growthAlerts || []).filter((x) => x.needsHealthStaffVerification);
        if (pendingStudentAlerts.length > 0) {
            badges.push(`<span class="badge badge-danger">⚠ ${pendingStudentAlerts.length} cảnh báo tăng trưởng chờ xác minh</span>`);
        }
        $("student-banner-badges").innerHTML = badges.join("");

        const allergyEl = $("student-allergy-banner");
        if (p.allergies.length > 0) {
            allergyEl.innerHTML = `<strong>Lưu ý dị ứng quan trọng:</strong> ` +
                p.allergies.map((a) => `${escapeHtml(a.allergen)}${a.instructions ? ` (${escapeHtml(a.instructions)})` : ""}`).join("; ");
            allergyEl.hidden = false;
        } else {
            allergyEl.hidden = true;
        }

        const alertEl = $("student-alert-banner");
        if (pendingStudentAlerts.length > 0) {
            const latest = pendingStudentAlerts[0];
            alertEl.innerHTML = `<strong>Cảnh báo tăng trưởng mới nhất:</strong> ${escapeHtml(latest.alertLabel)} (${escapeHtml(indicatorShortLabels[latest.indicator] || latest.indicator)}, Z = ${Number(latest.zScore).toFixed(2)}, nguồn ${escapeHtml(latest.referenceVersion)}, đo ngày ${fmtDate(latest.measuredOn)}) — đang chờ nhân viên y tế xác minh.`;
            alertEl.hidden = false;
        } else {
            alertEl.hidden = true;
        }
    }

    function renderGrowthChart() {
        const chartData = state.chart;
        if (!chartData) return;

        // Update tab active states
        document.querySelectorAll("#indicator-tabs .tab-button").forEach((btn) => {
            btn.setAttribute("aria-selected", btn.dataset.seriesKey === state.activeSeriesKey ? "true" : "false");
        });

        const series = chartData.series.find((s) => s.seriesKey === state.activeSeriesKey) || chartData.series[0];
        if (!series) return;

        const sourcesText = series.referenceSources.length > 0
            ? series.referenceSources.map((v) => `<span class="badge badge-who">${escapeHtml(v)}</span>`).join(" ")
            : `<span class="badge badge-danger">Chưa nạp dữ liệu chuẩn WHO</span>`;

        const transitionAlert = chartData.currentAge.completedMonths >= 61 && (series.seriesKey === "WeightForHeight" || series.seriesKey === "WeightForLength")
            ? `<div style="margin-top:.35rem"><strong>Lưu ý mốc 60–61 tháng:</strong> Trẻ đã đạt ${chartData.currentAge.completedMonths} tháng tuổi. Từ mốc 61 tháng, bộ chuẩn WHO-2007 không dùng WFL/WFH mà chuyển sang <strong>BMI theo tuổi (BMI-for-Age)</strong>.</div>`
            : chartData.currentAge.completedMonths >= 61 && series.seriesKey === "BodyMassIndexForAge"
                ? `<div style="margin-top:.35rem"><strong>Chuyển đổi chuẩn WHO-2007:</strong> Trẻ từ 61 tháng tuổi dùng chỉ số BMI theo tuổi thay thế cho WFH của WHO-2006.</div>`
                : (series.seriesKey === "WeightForLength" || series.seriesKey === "WeightForHeight")
                    ? `<div style="margin-top:.35rem"><strong>Tách chuẩn theo mốc 24 tháng:</strong> Các lần đo &lt; 24 tháng nằm trên tab <strong>WFL (WHO-2006-WFL)</strong>; các lần đo 24–60 tháng nằm trên tab <strong>WFH (WHO-2006)</strong> để đường cong khớp tuyệt đối với Z-score.</div>`
                    : "";

        $("chart-reference-callout").innerHTML = `
            <div><strong>Nguồn tham chiếu:</strong> ${sourcesText} &nbsp;|&nbsp; <strong>Trục hoành:</strong> ${escapeHtml(series.axisUnit)} &nbsp;|&nbsp; <strong>Đơn vị đo:</strong> ${escapeHtml(series.measurementUnit)}</div>
            <div style="margin-top:.25rem">${escapeHtml(series.referenceNote)}</div>
            ${transitionAlert}`;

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

        $("chart-transition-note").textContent = chartData.transitionSummary;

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
                        title: { display: true, text: axisLabelX },
                        ticks: { precision: 1 }
                    },
                    y: {
                        title: { display: true, text: axisLabelY }
                    }
                },
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: { boxWidth: 16, padding: 12 }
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
            tbody.innerHTML = `<tr><td colspan="${editable ? 8 : 7}" class="empty-row">Chưa có bản ghi đo tăng trưởng nào.</td></tr>`;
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

            const statureLine = `${Number(r.statureCm).toFixed(1)} cm (${fmtMethod(r.statureMethod)})` +
                (r.statureConversionNote
                    ? `<span class="row-detail">Chuẩn hóa: ${Number(r.standardizedStatureCm).toFixed(1)} cm</span>`
                    : "");

            const actionsCol = editable
                ? `<td>
                    <div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-growth" data-id="${r.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-growth" data-id="${r.id}">Xóa</button>
                    </div>
                   </td>`
                : "";

            return `<tr>
                <td><strong>${fmtDate(r.measuredOn)}</strong></td>
                <td>${r.age.completedMonths}t ${r.age.remainingDays}ng</td>
                <td>${Number(r.weightKg).toFixed(2)} kg</td>
                <td>${statureLine}</td>
                <td>${Number(r.bmi).toFixed(2)}</td>
                <td><span class="badge badge-who">${escapeHtml(r.referenceVersion)}</span></td>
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
                        <strong class="row-title">Ngày khám ${fmtDate(r.examinedOn)}</strong>
                        <span class="row-detail">${escapeHtml(r.recordedByName)}</span>
                    </div>
                    <p class="row-detail">${escapeHtml(r.notes)}</p>
                    ${editable ? `<div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-exam" data-id="${r.id}">Sửa</button>
                        <button type="button" class="button button-danger button-sm" data-action="delete-exam" data-id="${r.id}">Xóa</button>
                    </div>` : ""}
                </li>`).join("");
        }

        // 2. Allergies
        const allergyList = $("allergy-list");
        if (!p.allergies.length) {
            allergyList.innerHTML = `<li class="empty-row">Không ghi nhận dị ứng.</li>`;
        } else {
            allergyList.innerHTML = p.allergies.map((a) => `
                <li>
                    <div class="clinical-item-head">
                        <strong class="row-title"><span class="badge badge-warn">⚠</span> ${escapeHtml(a.allergen)}</strong>
                    </div>
                    <p class="row-detail">${escapeHtml(a.instructions || "Chưa có hướng dẫn xử trí cụ thể.")}</p>
                    ${editable ? `<div class="actions">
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
                    <p class="row-detail">Ghi nhận bởi: ${escapeHtml(v.recordedByName)}</p>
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

    function renderAlertQueue(queue) {
        const list = $("growth-alerts-queue");
        if (!queue.growthAlerts.length) {
            list.innerHTML = `<li class="empty-row">Không có cảnh báo tăng trưởng nào đang chờ xác minh.</li>`;
        } else {
            list.innerHTML = queue.growthAlerts.map((item) => {
                const cls = badgeClassForCategory(item.alertCategory, true);
                const statusHtml = item.isVerified
                    ? `<span class="badge badge-normal">Đã xác minh (${escapeHtml(item.verificationOutcome)}) · ${escapeHtml(item.verifiedByName || "")} lúc ${fmtDateTime(item.verifiedAtUtc)}</span>`
                    : `<span class="badge badge-warn">Chờ nhân viên y tế xác minh</span>`;
                const verifyForm = !item.isVerified ? `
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
                            <strong class="row-title">
                                <a href="#student-banner" data-jump-student="${item.studentId}">${escapeHtml(item.studentName)} (${escapeHtml(item.studentCode)})</a>
                                ${item.classroomName ? ` · ${escapeHtml(item.classroomName)}` : ""}
                            </strong>
                            <span class="row-detail">Ngày đo ${fmtDate(item.measuredOn)} · ${escapeHtml(item.indicatorLabel)} · Nguồn ${escapeHtml(item.referenceVersion)}</span>
                        </div>
                        <div class="badge-group">
                            <span class="badge ${cls}">Z = ${Number(item.zScore).toFixed(2)} · ${escapeHtml(item.alertLabel)}</span>
                            ${statusHtml}
                        </div>
                    </div>
                    ${verifyForm}
                </li>`;
            }).join("");
        }

        const issueList = $("ref-issues-queue");
        if (!queue.referenceIssues.length) {
            issueList.innerHTML = `<li class="empty-row">Không có bản ghi nào bị thiếu hoặc ngoài khoảng chuẩn WHO.</li>`;
        } else {
            issueList.innerHTML = queue.referenceIssues.map((item) => {
                const isMissing = item.issueStatus === "MissingReference";
                const cls = isMissing ? "badge-danger" : "badge-warn";
                const label = isMissing ? "Thiếu dòng tham chiếu WHO" : "Ngoài khoảng trục WHO";
                const verifyForm = !item.isVerified ? `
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
                    </form>` : `<span class="badge badge-normal">Đã xác minh (${escapeHtml(item.verificationOutcome)}) · ${escapeHtml(item.verifiedByName || "")}</span>`;

                return `<li class="alert-queue-card">
                    <div class="clinical-item-head">
                        <div>
                            <strong class="row-title">
                                <a href="#student-banner" data-jump-student="${item.studentId}">${escapeHtml(item.studentName)} (${escapeHtml(item.studentCode)})</a>
                                ${item.classroomName ? ` · ${escapeHtml(item.classroomName)}` : ""}
                            </strong>
                            <span class="row-detail">Ngày đo ${fmtDate(item.measuredOn)} · ${escapeHtml(item.indicatorLabel)} · Ghi nhận lúc ${fmtDateTime(item.occurredAtUtc)}</span>
                        </div>
                        <span class="badge ${cls}">${label}</span>
                    </div>
                    ${verifyForm}
                </li>`;
            }).join("");
        }
    }

    function renderNotices(notices) {
        const list = $("notice-list");
        if (!notices || !notices.length) {
            list.innerHTML = `<li class="empty-row">Chưa có thông báo sức khỏe nào.</li>`;
            return;
        }
        list.innerHTML = notices.map((n) => `
            <li>
                <div class="clinical-item-head">
                    <strong class="row-title">${escapeHtml(n.title)}</strong>
                    <span class="row-detail">${fmtDateTime(n.createdAtUtc)}</span>
                </div>
                <p class="row-detail">${escapeHtml(n.body)}</p>
            </li>`).join("");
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

    // Form reset helpers
    function resetGrowthForm() {
        $("growth-edit-id").value = "";
        $("growth-form-title").textContent = "Ghi nhận lần đo mới";
        $("growth-submit-btn").textContent = "Lưu lần đo & tính Z-score";
        $("growth-cancel-btn").hidden = true;
        if (state.overview?.today) $("growth-date").value = state.overview.today;
        $("growth-weight").value = "";
        $("growth-stature").value = "";
        const months = state.chart?.currentAge?.completedMonths ?? 36;
        $("growth-method").value = months < 24 ? "RecumbentLength" : "StandingHeight";
    }

    function resetExamForm() {
        $("exam-edit-id").value = "";
        $("exam-submit-btn").textContent = "Lưu lần khám";
        $("exam-cancel-btn").hidden = true;
        if (state.overview?.today) $("exam-date").value = state.overview.today;
        $("exam-notes").value = "";
        $("exam-flag-alert").checked = false;
    }

    function resetAllergyForm() {
        $("allergy-edit-id").value = "";
        $("allergy-submit-btn").textContent = "Lưu dị ứng";
        $("allergy-cancel-btn").hidden = true;
        $("allergy-name").value = "";
        $("allergy-instructions").value = "";
    }

    function resetVaccinationForm() {
        $("vaccination-edit-id").value = "";
        $("vaccination-submit-btn").textContent = "Lưu mũi tiêm";
        $("vaccination-cancel-btn").hidden = true;
        $("vaccination-name").value = "";
        $("vaccination-dose").value = "1";
        if (state.overview?.today) $("vaccination-date").value = state.overview.today;
    }

    async function loadAll(keepStudent = true) {
        showFeedback("");
        const prevStudentId = keepStudent ? state.selectedStudentId : null;
        const overview = await api("/api/care/health/overview");
        state.overview = overview;
        if (prevStudentId) state.selectedStudentId = prevStudentId;

        renderRoleAndHeader(overview);
        populateFilters(overview);
        renderNotices(overview.notifications);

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
        loadSelectedStudent(true).catch((err) => showFeedback(err.message, true));
    });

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

    $("alerts-include-verified").addEventListener("change", () => {
        loadAlertQueue().catch((err) => showFeedback(err.message, true));
    });

    // Growth form submit
    $("growth-form").addEventListener("submit", async (e) => {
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
    });
    $("growth-cancel-btn").addEventListener("click", resetGrowthForm);

    // Health exam form submit
    $("exam-form").addEventListener("submit", async (e) => {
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
    });
    $("exam-cancel-btn").addEventListener("click", resetExamForm);

    // Allergy form submit
    $("allergy-form").addEventListener("submit", async (e) => {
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
    });
    $("allergy-cancel-btn").addEventListener("click", resetAllergyForm);

    // Vaccination form submit
    $("vaccination-form").addEventListener("submit", async (e) => {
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
    });
    $("vaccination-cancel-btn").addEventListener("click", resetVaccinationForm);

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
                $("growth-form-title").textContent = `Chỉnh sửa lần đo ngày ${fmtDate(item.measuredOn)}`;
                $("growth-submit-btn").textContent = "Cập nhật & tính lại Z-score";
                $("growth-cancel-btn").hidden = false;
                $("growth-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-growth") {
                if (!window.confirm("Bạn chắc chắn muốn xóa lần đo tăng trưởng này?")) return;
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
                $("exam-submit-btn").textContent = "Cập nhật lần khám";
                $("exam-cancel-btn").hidden = false;
                $("exam-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-exam") {
                if (!window.confirm("Bạn chắc chắn muốn xóa lần khám sức khỏe này?")) return;
                await api(`/api/care/health/records/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa bản ghi khám sức khỏe.");
                await loadSelectedStudent(true);
            } else if (action === "edit-allergy") {
                const item = state.profile?.allergies?.find((x) => x.id === id);
                if (!item) return;
                $("allergy-edit-id").value = String(item.id);
                $("allergy-name").value = item.allergen;
                $("allergy-instructions").value = item.instructions || "";
                $("allergy-submit-btn").textContent = "Cập nhật dị ứng";
                $("allergy-cancel-btn").hidden = false;
                $("allergy-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-allergy") {
                if (!window.confirm("Bạn chắc chắn muốn xóa thông tin dị ứng này?")) return;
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
                $("vaccination-submit-btn").textContent = "Cập nhật mũi tiêm";
                $("vaccination-cancel-btn").hidden = false;
                $("vaccination-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-vac") {
                if (!window.confirm("Bạn chắc chắn muốn xóa bản ghi tiêm chủng này?")) return;
                await api(`/api/care/health/vaccinations/${id}`, { method: "DELETE" });
                showFeedback("Đã xóa bản ghi tiêm chủng.");
                await loadSelectedStudent(true);
            }
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    // Delegated submit for alert verification forms
    document.addEventListener("submit", async (e) => {
        const form = e.target.closest("[data-verify-record]");
        if (!form) return;
        e.preventDefault();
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

    // Initial bootstrap
    loadAll(false).catch((err) => showFeedback(err.message, true));
})();
