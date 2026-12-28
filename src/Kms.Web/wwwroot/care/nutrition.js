(() => {
    const token = document.querySelector('meta[name="nutrition-token"]')?.content ?? "";

    const state = {
        overview: null,
        activeTab: "menus",
        filteredMenus: [],
        selectedMenuId: null,
        menuDetail: null,
        hideEmptyDays: true,
        ingredients: [],
        selectedIngredientHistoryId: null,
        targetsOverview: null
    };

    const $ = (id) => document.getElementById(id);

    const slotOrder = { Breakfast: 1, Lunch: 2, AfternoonSnack: 3 };

    const fullLocalDate = new Intl.DateTimeFormat("vi-VN", {
        timeZone: "Asia/Ho_Chi_Minh", dateStyle: "full"
    });

    function fmtFullDate(isoDate) {
        if (!isoDate) return "—";
        const text = fullLocalDate.format(new Date(`${isoDate}T12:00:00Z`));
        return text ? text.charAt(0).toUpperCase() + text.slice(1) : text;
    }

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

    function fmtShortDay(isoDate) {
        if (!isoDate) return "";
        const parts = String(isoDate).split("-");
        if (parts.length !== 3) return isoDate;
        return `${parts[2]}/${parts[1]}`;
    }

    function fmtDateTime(iso) {
        if (!iso) return "—";
        const normalized = /(?:Z|[+-]\d{2}:\d{2})$/.test(String(iso)) ? iso : `${iso}Z`;
        const d = new Date(normalized);
        const day = d.toLocaleDateString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" });
        const time = d.toLocaleTimeString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", hour: "2-digit", minute: "2-digit", hour12: false });
        return `${day} · ${time}`;
    }

    function fmtNum(val, decimals = 1) {
        const n = Number(val ?? 0);
        return Number.isFinite(n) ? n.toLocaleString("vi-VN", { maximumFractionDigits: decimals }) : "0";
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

    function statusShortLabel(status) {
        if (status === "BelowMin") return "Thiếu";
        if (status === "AboveMax") return "Vượt định mức";
        if (status === "InRange") return "Đạt";
        return "Chưa có định mức";
    }

    function statusBadgeClass(status) {
        if (status === "BelowMin") return "badge-warn";
        if (status === "AboveMax") return "badge-danger";
        if (status === "InRange") return "badge-normal";
        return "badge-muted";
    }

    function cellClassForStatus(status) {
        if (status === "BelowMin") return "cell-below-min";
        if (status === "AboveMax") return "cell-above-max";
        if (status === "InRange") return "cell-in-range";
        return "";
    }

    function switchTab(tabName) {
        if ((tabName === "ingredients" || tabName === "targets") && !canManage()) {
            tabName = "menus";
        }
        state.activeTab = tabName;

        for (const key of ["menus", "ingredients", "targets"]) {
            const btn = $(`tab-btn-${key}`);
            const panel = $(`panel-${key}`);
            const active = key === tabName;
            if (btn) btn.setAttribute("aria-selected", String(active));
            if (panel) panel.hidden = !active;
        }
    }

    function renderRoleHeader(overview) {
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

        const editable = roles.canManageHealthRecords;
        const titleEl = $("workspace-title");
        if (titleEl) {
            titleEl.textContent = editable
                ? "Dinh dưỡng, Thực đơn & Kho nguyên liệu"
                : "Dinh dưỡng & Thực đơn tuần";
        }

        if (editable) {
            $("workspace-description").textContent =
                "Quản lý thực đơn tuần theo khối, đối chiếu định mức Kcal & P:L:G, kho nguyên liệu và cảnh báo dị ứng toàn trường.";
        } else if (roles.isAssignedTeacher) {
            $("workspace-description").textContent =
                "Theo dõi thực đơn tuần đã công bố và cảnh báo dị ứng cho học sinh lớp bạn phụ trách.";
        } else if (roles.isGuardian) {
            $("workspace-description").textContent =
                "Xem thực đơn tuần đã công bố của khối con bạn và cảnh báo nguyên liệu dị ứng riêng của con.";
        }

        const tabsBar = $("workspace-tabs");
        if (tabsBar) tabsBar.hidden = !editable;
        $("tab-btn-ingredients").hidden = !editable;
        $("tab-btn-targets").hidden = !editable;
        if ($("nav-tab-ingredients")) $("nav-tab-ingredients").hidden = !editable;
        if ($("nav-tab-targets")) $("nav-tab-targets").hidden = !editable;
        const createDisc = $("create-menu-disclosure");
        if (createDisc) createDisc.hidden = !roles.isHealthStaff;
        const togglePortionBtn = $("toggle-portion-form");
        if (togglePortionBtn) togglePortionBtn.hidden = !editable;
        $("portion-form").hidden = true;
        $("menu-demand-panel").hidden = !editable;

        if (!$("new-menu-week").value && overview.currentMonday) {
            $("new-menu-week").value = overview.currentMonday;
        }
        if (!$("target-effective-from").value && overview.today) {
            $("target-effective-from").value = overview.today;
        }
    }

    function populateAgeGroupSelects(ageGroups) {
        const filterWrap = $("menu-age-group-filter-wrap");
        const singlePill = $("single-age-group-pill");
        const hasMultipleGroups = ageGroups.length > 1;
        if (filterWrap) filterWrap.hidden = !hasMultipleGroups;
        if (singlePill) {
            if (ageGroups.length === 1) {
                singlePill.textContent = `Khối: ${ageGroups[0].name}`;
                singlePill.hidden = false;
            } else {
                singlePill.hidden = true;
            }
        }

        const filterSel = $("menu-age-group-filter");
        const prevFilter = filterSel.value;
        filterSel.innerHTML = `<option value="">Tất cả khối trong phạm vi</option>` +
            ageGroups.map((g) => `<option value="${g.id}">${escapeHtml(g.name)} (${g.minimumCompletedMonths}–${g.maximumCompletedMonths}t)</option>`).join("");
        if (hasMultipleGroups && prevFilter && ageGroups.some((g) => String(g.id) === prevFilter)) {
            filterSel.value = prevFilter;
        } else {
            filterSel.value = "";
        }

        const opts = ageGroups.map((g) => `<option value="${g.id}">${escapeHtml(g.name)} (${escapeHtml(g.code)})</option>`).join("");
        const newMenuGroup = $("new-menu-age-group");
        const targetGroup = $("target-age-group");
        const prevNew = newMenuGroup.value;
        const prevTarget = targetGroup.value;
        newMenuGroup.innerHTML = opts;
        targetGroup.innerHTML = opts;
        if (prevNew) newMenuGroup.value = prevNew;
        if (prevTarget) targetGroup.value = prevTarget;
    }

    function updateMenuPager() {
        const pager = $("menu-pager");
        if (!pager) return;
        const list = state.filteredMenus;
        const idx = list.findIndex((m) => m.id === state.selectedMenuId);
        const show = list.length > 1 && idx >= 0;
        pager.hidden = !show;
        if (!show) return;
        $("menu-pager-index").textContent = `${idx + 1} / ${list.length}`;
        $("menu-prev").disabled = idx <= 0;
        $("menu-next").disabled = idx >= list.length - 1;
    }

    function renderMenuSelector() {
        const overview = state.overview;
        if (!overview) return;

        const filterGroupId = Number($("menu-age-group-filter").value || 0);
        const menus = (overview.menus || []).filter((m) => !filterGroupId || m.ageGroupId === filterGroupId);
        state.filteredMenus = menus;

        const select = $("menu-select");
        const selectorFields = $("menu-selector-fields");
        const hasAnyOverviewMenus = (overview.menus || []).length > 0;
        if (selectorFields) selectorFields.hidden = !hasAnyOverviewMenus;
        if (!menus.length) {
            select.innerHTML = "";
            state.selectedMenuId = null;
            $("no-menus-note").hidden = false;
            $("menu-detail-workspace").hidden = true;
            updateMenuPager();
            return;
        }

        $("no-menus-note").hidden = true;
        if (!menus.some((m) => m.id === state.selectedMenuId)) {
            state.selectedMenuId = (menus.find(m => m.weekStartsOn === overview.currentMonday) || menus[0]).id;
        }

        const showGroupInOption = (overview.ageGroups || []).length > 1;
        select.innerHTML = menus.map((m) => {
            const status = m.isPublished ? "Đã duyệt" : m.submittedAtUtc ? "Chờ BGH duyệt" : "Nháp";
            const groupPrefix = showGroupInOption ? `${m.ageGroupName} · ` : "";
            return `<option value="${m.id}">${escapeHtml(groupPrefix)}Tuần ${fmtDate(m.weekStartsOn)} – ${fmtDate(m.weekEndsOn)} · ${status} (${m.portionCount} món)</option>`;
        }).join("");
        select.value = String(state.selectedMenuId);
        updateMenuPager();
    }

    async function loadSelectedMenu() {
        if (!state.selectedMenuId) {
            $("menu-detail-workspace").hidden = true;
            return;
        }
        const id = state.selectedMenuId;
        const detail = await api(`/api/care/nutrition/menus/${id}`);
        if (state.selectedMenuId !== id) return;
        state.menuDetail = detail;
        renderMenuDetail(detail);
        $("menu-detail-workspace").hidden = false;
    }

    function slotBadgeClass(slot) {
        if (slot === "Lunch") return "badge-meal-lunch";
        if (slot === "AfternoonSnack") return "badge-meal-snack";
        return "badge-who";
    }

    function renderDailyNutritionTable(detail) {
        const tbody = $("daily-nutrition-body");
        const days = state.hideEmptyDays
            ? detail.days.filter((d) => d.portions.length > 0)
            : detail.days;

        if (!days.length) {
            tbody.innerHTML = `<tr><td colspan="7" class="empty-row">Chưa có ngày nào được lên món trong tuần này.</td></tr>`;
            return;
        }

        tbody.innerHTML = days.map((d) => {
            const hasPortions = d.portions.length > 0;
            const dc = d.targetComparison;
            const renderCell = (mainText, evalObj, unit) => {
                if (!hasPortions) return `<td class="empty-row">—</td>`;
                const st = evalObj?.status || "NoTarget";
                const cls = cellClassForStatus(st);
                const badge = evalObj
                    ? `<span class="badge ${statusBadgeClass(st)}">${statusShortLabel(st)}</span>`
                    : "";
                const range = evalObj ? `<span class="cell-sub">Định mức: ${fmtNum(evalObj.minValue)}–${fmtNum(evalObj.maxValue)} ${unit}</span>` : "";
                return `<td class="${cls}"><div class="cell-top"><span>${mainText}</span>${badge}</div>${range}</td>`;
            };

            const overallBadge = !hasPortions
                ? `<span class="badge badge-muted">Chưa có món</span>`
                : !dc.hasTarget
                    ? `<span class="badge badge-muted">Chưa có định mức</span>`
                    : dc.allInRange
                        ? `<span class="badge badge-normal">Đạt định mức</span>`
                        : `<span class="badge badge-danger">Ngoài ngưỡng (${dc.outOfRangeCount}/4)</span>`;

            return `<tr>
                <td class="col-nowrap"><strong>${escapeHtml(d.dayOfWeekLabel)}</strong><span class="cell-sub">${fmtDate(d.date)}</span></td>
                <td class="col-nowrap">${d.portions.length}</td>
                ${renderCell(`${fmtNum(d.totals.kcal)} kcal`, dc.energyKcal, "kcal")}
                ${renderCell(`${fmtNum(d.totals.proteinGrams)}g (${fmtNum(d.totals.proteinPercent)}%)`, dc.proteinPercent, "%")}
                ${renderCell(`${fmtNum(d.totals.fatGrams)}g (${fmtNum(d.totals.fatPercent)}%)`, dc.fatPercent, "%")}
                ${renderCell(`${fmtNum(d.totals.carbohydrateGrams)}g (${fmtNum(d.totals.carbohydratePercent)}%)`, dc.carbohydratePercent, "%")}
                <td class="col-nowrap">${overallBadge}</td>
            </tr>`;
        }).join("");
    }

    function renderMenuDetail(detail) {
        const editable = state.overview?.roles.isHealthStaff && !detail.isPublished && !detail.submittedAtUtc;
        const canApprove = state.overview?.roles.isManagement;
        const reviewStatus = detail.isPublished ? "Đã duyệt" : detail.submittedAtUtc ? "Chờ BGH duyệt" : "Bản nháp";

        $("menu-title").textContent = `Thực đơn ${detail.ageGroupName} · Tuần ${fmtDate(detail.weekStartsOn)} – ${fmtDate(detail.weekEndsOn)}`;
        $("menu-meta").textContent =
            `Người lập: ${detail.createdByName} · ${detail.daysWithPortionsCount}/7 ngày đã lên món` +
            (detail.isPublished ? ` · Công bố ${fmtDateTime(detail.publishedAtUtc)}` : ` · ${reviewStatus}`);

        const statusBadge = $("menu-status-badge");
        statusBadge.textContent = reviewStatus;
        statusBadge.className = `badge ${detail.isPublished ? "badge-normal" : "badge-warn"}`;

        $("menu-submit-btn").hidden = !editable;
        $("menu-publish-btn").hidden = !(canApprove && detail.submittedAtUtc && !detail.isPublished);
        $("menu-unpublish-btn").hidden = !(canApprove && (detail.isPublished || detail.submittedAtUtc));
        $("toggle-portion-form").hidden = !editable;
        if (!editable) $("portion-form").hidden = true;
        renderStudentSubstitutions(detail, editable);

        // 1. Allergy warning panel (concise, actionable) + collapsible unverified allergen review
        const allergyEl = $("menu-allergy-panel");
        const warnings = detail.allergyWarnings || [];
        const unverified = detail.unverifiedAllergenIngredients || [];
        const needsReview = detail.allergenCheckStatus === "NeedsReview" || unverified.length > 0;
        allergyEl.dataset.hasWarning = String(warnings.length > 0);
        allergyEl.dataset.needsReview = String(needsReview);

        // Build per-dish allergy lookup so matching dishes show an inline badge directly on the menu
        const dishAllergyMap = new Map();
        for (const w of warnings) {
            for (const m of (w.matchedItems || [])) {
                const key = `${m.servesOn}|${m.dishName}`;
                if (!dishAllergyMap.has(key)) dishAllergyMap.set(key, []);
                dishAllergyMap.get(key).push({
                    studentName: w.studentName,
                    allergen: w.allergen,
                    ingredientName: m.ingredientName
                });
            }
        }

        let allergyHtml = "";
        if (!warnings.length && !needsReview) {
            allergyHtml = `<strong>✓ Không phát hiện cảnh báo dị ứng</strong> đối với học sinh thuộc phạm vi theo dõi của bạn trong tuần này.`;
        } else if (!warnings.length && needsReview) {
            allergyHtml = `<strong>✓ Chưa phát hiện món trùng dị ứng đã khai báo</strong> trong phạm vi theo dõi của bạn.`;
        } else {
            const scopeHint = editable
                ? "toàn khối"
                : state.overview?.roles?.isAssignedTeacher
                    ? "lớp bạn phụ trách"
                    : "con của bạn";
            allergyHtml = `
                <div class="allergy-panel-head">
                    <strong>⚠ Cảnh báo dị ứng trong thực đơn (${warnings.length} cảnh báo · ${scopeHint})</strong>
                    <a class="allergy-jump-link" href="#portions-panel">Xem món trùng ↓</a>
                </div>
                <div class="allergy-warning-cards">
                    ${warnings.map((w) => `
                        <div class="allergy-warning-card">
                            <div class="allergy-warning-head">
                                <strong>${escapeHtml(w.studentName)} · ${escapeHtml(w.classroomName)}</strong>
                                <span class="badge badge-danger">Dị ứng: ${escapeHtml(w.allergen)}</span>
                            </div>
                            <div class="allergy-warning-dishes">
                                <strong>Món cần tránh:</strong> ${w.matchedItems.map((m) =>
                                    `${fmtShortDay(m.servesOn)} (${escapeHtml(m.slotLabel)}) — ${escapeHtml(m.dishName)}`
                                ).join("; ")}
                            </div>
                            ${w.instructions ? `<div class="allergy-warning-note">Lưu ý: ${escapeHtml(w.instructions)}</div>` : ""}
                        </div>`).join("")}
                </div>`;
        }

        if (needsReview && unverified.length > 0) {
            const summaryTitle = editable
                ? `⚠ Cần bổ sung khai báo dị nguyên cho ${unverified.length} nguyên liệu trong kho`
                : `⚠ Có ${unverified.length} nguyên liệu đang chờ bộ phận dinh dưỡng bổ sung thông tin dị nguyên`;
            allergyHtml += `
                <details class="allergen-review-details">
                    <summary>
                        <span>${summaryTitle}</span>
                        <span class="allergen-review-toggle">Xem danh sách (${unverified.length}) ▾</span>
                    </summary>
                    <div class="allergen-review-body">
                        <ul class="allergen-review-list">
                            ${unverified.map((u) => `
                                <li>
                                    <strong>${escapeHtml(u.ingredientName)}</strong>${u.usedInDishes?.length ? ` <span class="row-detail">(${escapeHtml(u.usedInDishes.join(", "))})</span>` : ""}
                                </li>`).join("")}
                        </ul>
                    </div>
                </details>`;
        }
        allergyEl.innerHTML = allergyHtml;

        // 2. Weekly average vs NutritionTarget cards (status pill at top-right)
        const target = detail.activeTarget;
        const avg = detail.weeklyAverageTotals;
        const cmp = detail.weeklyAverageComparison;

        $("menu-target-note").textContent = target
            ? `Định mức khối ${detail.ageGroupName} (từ ${fmtDate(target.effectiveFrom)}): ${target.minEnergyKcal}–${target.maxEnergyKcal} kcal/ngày · P ${target.minProteinPercent}–${target.maxProteinPercent}% · L ${target.minFatPercent}–${target.maxFatPercent}% · G ${target.minCarbohydratePercent}–${target.maxCarbohydratePercent}%.`
            : (cmp.note || "Chưa cấu hình định mức dinh dưỡng hiệu lực cho khối tuổi này.");

        const makeCard = (label, valueText, subText, evalObj, unit) => {
            const st = evalObj?.status || "NoTarget";
            const rangeText = evalObj
                ? `Định mức: ${fmtNum(evalObj.minValue)} – ${fmtNum(evalObj.maxValue)} ${unit}`
                : "Chưa cấu hình định mức";
            return `
                <div class="metric-card" data-status="${escapeHtml(st)}">
                    <div class="metric-card-head">
                        <span class="metric-label">${label}</span>
                        <span class="badge ${statusBadgeClass(st)}">${statusShortLabel(st)}</span>
                    </div>
                    <span class="metric-value">${valueText}</span>
                    ${subText ? `<span class="metric-sub">${subText}</span>` : ""}
                    <span class="metric-target">${rangeText}</span>
                </div>`;
        };

        $("menu-avg-cards").innerHTML = [
            makeCard("Năng lượng TB", `${fmtNum(avg.kcal)} kcal`, `Trung bình ${detail.daysWithPortionsCount} ngày có món`, cmp.energyKcal, "kcal"),
            makeCard("Đạm · Protein", `${fmtNum(avg.proteinPercent)}%`, `${fmtNum(avg.proteinGrams)} g / ngày`, cmp.proteinPercent, "%"),
            makeCard("Béo · Lipid", `${fmtNum(avg.fatPercent)}%`, `${fmtNum(avg.fatGrams)} g / ngày`, cmp.fatPercent, "%"),
            makeCard("Bột đường · Glucid", `${fmtNum(avg.carbohydratePercent)}%`, `${fmtNum(avg.carbohydrateGrams)} g / ngày`, cmp.carbohydratePercent, "%")
        ].join("");

        // 3. Daily breakdown table
        renderDailyNutritionTable(detail);

        // 4. Populate portion date dropdown for this menu's 7 days
        const dateSelect = $("portion-date");
        const prevDate = dateSelect.value;
        dateSelect.innerHTML = detail.days.map((d) =>
            `<option value="${d.date}">${escapeHtml(d.dayOfWeekLabel)} (${fmtDate(d.date)})</option>`).join("");
        if (prevDate && detail.days.some((d) => d.date === prevDate)) {
            dateSelect.value = prevDate;
        }

        // 5. Render daily portions cards (chronological Sáng -> Trưa -> Xế, dish-level allergy badge, compact empty days)
        const daysGrid = $("days-portions-grid");
        const emptySummary = $("empty-days-summary");
        const activeDays = detail.days.filter((d) => d.portions.length > 0);
        const emptyDays = detail.days.filter((d) => d.portions.length === 0);

        if (!activeDays.length) {
            daysGrid.innerHTML = `<p class="empty-row" style="grid-column: 1 / -1;">Thực đơn tuần này chưa có món ăn nào.</p>`;
            if (emptySummary) emptySummary.hidden = true;
        } else {
            daysGrid.innerHTML = activeDays.map((d) => {
                const sortedPortions = [...d.portions].sort((a, b) =>
                    (slotOrder[a.slot] ?? 9) - (slotOrder[b.slot] ?? 9) || a.id - b.id);

                const portionsHtml = sortedPortions.map((p) => {
                    const matchedAllergies = dishAllergyMap.get(`${p.servesOn}|${p.dishName}`) || [];
                    const hasAllergy = matchedAllergies.length > 0;
                    let allergyStripHtml = "";
                    if (hasAllergy) {
                        const allergens = [...new Set(matchedAllergies.map((x) => x.allergen))].join(", ");
                        const students = [...new Set(matchedAllergies.map((x) => x.studentName))].join(", ");
                        allergyStripHtml = `<div class="portion-allergy-strip"><span>⚠ Chứa dị nguyên: ${escapeHtml(allergens)}</span><span>· ${escapeHtml(students)}</span></div>`;
                    }

                    return `
                        <div class="portion-card${hasAllergy ? " portion-card--allergy" : ""}">
                            <div class="portion-card-head">
                                <div class="portion-title-group">
                                    <span class="badge ${slotBadgeClass(p.slot)}">${escapeHtml(p.slotLabel)}</span>
                                    <strong class="portion-dish-name">${escapeHtml(p.dishName)}</strong>
                                </div>
                                <span class="portion-kcal">${fmtNum(p.totals.kcal)} kcal</span>
                            </div>
                            ${allergyStripHtml}
                            <details class="portion-details">
                                <summary>
                                    <span>Định lượng (${p.ingredients.length} nguyên liệu) · P ${fmtNum(p.totals.proteinPercent)}% · L ${fmtNum(p.totals.fatPercent)}% · G ${fmtNum(p.totals.carbohydratePercent)}%</span>
                                    <span class="portion-details-caret" aria-hidden="true">▾</span>
                                </summary>
                                <ul class="portion-ing-list">
                                    ${p.ingredients.map((i) =>
                                        `<li>${escapeHtml(i.ingredientName)}: <strong>${fmtNum(i.gramsPerChild)} g</strong> (${fmtNum(i.kcal)} kcal · P ${fmtNum(i.proteinGrams)}g · L ${fmtNum(i.fatGrams)}g · G ${fmtNum(i.carbohydrateGrams)}g)</li>`).join("")}
                                </ul>
                            </details>
                            ${editable ? `<div class="actions">
                                <button type="button" class="button button-secondary button-sm" data-action="edit-portion" data-id="${p.id}">Sửa món</button>
                                <button type="button" class="button button-danger button-sm" data-action="delete-portion" data-id="${p.id}">Xóa</button>
                            </div>` : ""}
                        </div>`;
                }).join("");

                return `<article class="day-card">
                    <div class="day-card-head">
                        <strong>${escapeHtml(d.dayOfWeekLabel)} · ${fmtDate(d.date)}</strong>
                        <span class="day-kcal-pill">${fmtNum(d.totals.kcal)} kcal</span>
                    </div>
                    ${portionsHtml}
                </article>`;
            }).join("");

            if (emptySummary) {
                if (emptyDays.length > 0) {
                    const labels = emptyDays.map((d) => `${d.dayOfWeekLabel} (${fmtShortDay(d.date)})`).join(" · ");
                    emptySummary.innerHTML = `<strong>Chưa lên món (${emptyDays.length} ngày):</strong> ${escapeHtml(labels)}`;
                    emptySummary.hidden = false;
                } else {
                    emptySummary.hidden = true;
                }
            }
        }

        // 6. Weekly ingredient demand vs warehouse stock (staff/management only)
        if (editable) {
            const demands = detail.ingredientDemands || [];
            const shortageCount = demands.filter((x) => !x.isSufficient).length;
            $("demand-summary-note").textContent =
                `Ước tính trên ${detail.activeStudentCountInAgeGroup} trẻ đang xếp lớp thuộc khối ${detail.ageGroupName}. ` +
                (shortageCount > 0
                    ? `Cảnh báo: có ${shortageCount} nguyên liệu chưa đủ tồn kho cho tuần này!`
                    : demands.length > 0 ? "Toàn bộ nguyên liệu đều đủ tồn kho dự kiến." : "Chưa có nguyên liệu nào trong thực đơn.");

            const demandBody = $("demand-table-body");
            if (!demands.length) {
                demandBody.innerHTML = `<tr><td colspan="7" class="empty-row">Chưa có món ăn / nguyên liệu để dự trù kho.</td></tr>`;
            } else {
                demandBody.innerHTML = demands.map((item) => `
                    <tr class="${item.isSufficient ? "" : "cell-above-max"}">
                        <td><strong>${escapeHtml(item.ingredientName)}</strong></td>
                        <td>${fmtNum(item.gramsPerChildTotal, 2)} g</td>
                        <td>${item.activeStudentCount}</td>
                        <td>${fmtNum(item.estimatedTotalGrams, 1)} g</td>
                        <td>${fmtNum(item.currentStockGrams, 1)} g</td>
                        <td>${item.shortageGrams > 0 ? `<strong>${fmtNum(item.shortageGrams, 1)} g</strong>` : "0 g"}</td>
                        <td><span class="badge ${item.isSufficient ? "badge-normal" : "badge-danger"}">${item.isSufficient ? "Đủ kho" : "Thiếu kho"}</span></td>
                    </tr>`).join("");
            }
        }
    }

    // --- Dynamic Portion Ingredient Rows ---
    function buildIngredientOptionsHtml(selectedId = "") {
        if (!state.ingredients.length) {
            return `<option value="">-- Chưa có nguyên liệu (hãy thêm ở Tab Kho nguyên liệu) --</option>`;
        }
        return `<option value="">-- Chọn nguyên liệu --</option>` +
            state.ingredients.map((i) =>
                `<option value="${i.id}" ${String(i.id) === String(selectedId) ? "selected" : ""}>${escapeHtml(i.name)} (${fmtNum(i.energyKcalPer100G)} kcal/100g · tồn ${fmtNum(i.currentStockGrams)}g)</option>`).join("");
    }

    function syncRemoveRowButtons() {
        const rows = $("portion-ingredient-rows").querySelectorAll(".ingredient-row");
        const onlyOne = rows.length <= 1;
        rows.forEach((r) => {
            const btn = r.querySelector("[data-remove-ing-row]");
            if (btn) btn.disabled = onlyOne;
        });
    }

    function appendIngredientRow(ingredientId = "", grams = "") {
        const container = $("portion-ingredient-rows");
        const row = document.createElement("div");
        row.className = "ingredient-row";
        row.innerHTML = `
            <select class="ing-row-select" aria-label="Nguyên liệu" required>${buildIngredientOptionsHtml(ingredientId)}</select>
            <input class="ing-row-grams" type="number" step="0.1" min="0.1" max="10000" placeholder="Gram / trẻ" value="${escapeHtml(String(grams))}" aria-label="Định lượng gram mỗi trẻ" required>
            <button type="button" class="button button-danger button-sm" data-remove-ing-row>Xóa</button>`;
        container.appendChild(row);
        syncRemoveRowButtons();
        updatePortionLivePreview();
    }

    function updatePortionLivePreview() {
        const rows = $("portion-ingredient-rows").querySelectorAll(".ingredient-row");
        let kcal = 0, p = 0, f = 0, c = 0;
        rows.forEach((r) => {
            const id = Number(r.querySelector(".ing-row-select")?.value || 0);
            const g = Number(r.querySelector(".ing-row-grams")?.value || 0);
            const ing = state.ingredients.find((x) => x.id === id);
            if (!ing || !(g > 0)) return;
            const factor = g / 100;
            kcal += Number(ing.energyKcalPer100G) * factor;
            p += Number(ing.proteinGramsPer100G) * factor;
            f += Number(ing.fatGramsPer100G) * factor;
            c += Number(ing.carbohydrateGramsPer100G) * factor;
        });
        const macroKcal = p * 4 + f * 9 + c * 4;
        const pPct = macroKcal > 0 ? (p * 4 * 100) / macroKcal : 0;
        const fPct = macroKcal > 0 ? (f * 9 * 100) / macroKcal : 0;
        const cPct = macroKcal > 0 ? (c * 4 * 100) / macroKcal : 0;
        $("portion-live-preview").textContent =
            `Ước tính món: ${fmtNum(kcal)} kcal · P: ${fmtNum(p)}g (${fmtNum(pPct)}%) · L: ${fmtNum(f)}g (${fmtNum(fPct)}%) · G: ${fmtNum(c)}g (${fmtNum(cPct)}%)`;
    }

    function resetPortionForm(closeForm = true) {
        $("portion-edit-id").value = "";
        $("portion-form-title").textContent = "Thêm món ăn vào thực đơn tuần";
        $("portion-submit-btn").textContent = "Lưu món ăn";
        $("portion-cancel-btn").textContent = "Đóng";
        $("portion-cancel-btn").hidden = false;
        $("portion-dish").value = "";
        $("portion-ingredient-rows").innerHTML = "";
        appendIngredientRow();
        if (closeForm) $("portion-form").hidden = true;
    }

    // --- Tab 2: Ingredients & Stock Movements ---
    async function loadIngredients() {
        if (!canManage()) return;
        const search = ($("ing-search").value || "").trim();
        const url = search
            ? `/api/care/nutrition/ingredients?search=${encodeURIComponent(search)}`
            : "/api/care/nutrition/ingredients";
        const list = await api(url);
        state.ingredients = list;
        renderIngredients(list);

        // Refresh ingredient dropdowns in portion form & movement form
        const movSel = $("mov-ingredient");
        const prevMov = movSel.value;
        movSel.innerHTML = list.length
            ? list.map((i) => `<option value="${i.id}">${escapeHtml(i.name)} (tồn: ${fmtNum(i.currentStockGrams)} g)</option>`).join("")
            : `<option value="">Chưa có nguyên liệu</option>`;
        if (prevMov && list.some((i) => String(i.id) === prevMov)) movSel.value = prevMov;

        $("portion-ingredient-rows").querySelectorAll(".ing-row-select").forEach((sel) => {
            const prev = sel.value;
            sel.innerHTML = buildIngredientOptionsHtml(prev);
        });
        updatePortionLivePreview();
    }

    function renderAllergenCatalogCheckboxes(catalog) {
        const container = $("ing-allergen-checkboxes");
        if (!container) return;
        const items = catalog || [];
        container.innerHTML = items.map((a) => `
            <label class="allergen-checkbox-item">
                <input type="checkbox" name="ing-allergen-code" value="${escapeHtml(a.code)}">
                <span>${escapeHtml(a.displayName)}</span>
            </label>`).join("");
    }

    function syncAllergenModeVisibility() {
        const mode = $("ing-allergen-mode")?.value || "needsReview";
        const box = $("ing-allergen-declared-box");
        if (box) box.hidden = mode !== "declared";
    }

    function readDeclaredAllergensFromForm() {
        const mode = $("ing-allergen-mode")?.value || "needsReview";
        if (mode === "needsReview") return { ok: true, value: null };
        if (mode === "none") return { ok: true, value: "NONE" };
        const checked = Array.from(document.querySelectorAll('input[name="ing-allergen-code"]:checked'))
            .map((el) => el.value);
        const custom = ($("ing-allergen-custom")?.value || "")
            .split(/[,;/|]/)
            .map((s) => s.trim())
            .filter((s) => /[\p{L}\p{N}]/u.test(s));
        const all = [...checked, ...custom];
        if (all.length === 0) {
            return {
                ok: false,
                error: "Khi chọn Khai báo dị nguyên, vui lòng tick ít nhất một nhóm dị nguyên hoặc nhập tên dị nguyên hợp lệ (không chỉ gồm dấu câu)."
            };
        }
        return { ok: true, value: all.join(",") };
    }

    function populateAllergenFormFields(ing) {
        const checkboxes = Array.from(document.querySelectorAll('input[name="ing-allergen-code"]'));
        checkboxes.forEach((cb) => { cb.checked = false; });
        $("ing-allergen-custom").value = "";

        if (!ing || ing.allergenStatus === "NeedsReview" || !ing.declaredAllergens) {
            $("ing-allergen-mode").value = "needsReview";
        } else if (ing.allergenStatus === "VerifiedNone" || ing.declaredAllergens === "NONE") {
            $("ing-allergen-mode").value = "none";
        } else {
            $("ing-allergen-mode").value = "declared";
            const knownCodes = new Set(checkboxes.map((cb) => cb.value.toUpperCase()));
            const tokens = String(ing.declaredAllergens)
                .split(/[,;/|]/)
                .map((s) => s.trim())
                .filter(Boolean);
            const custom = [];
            tokens.forEach((tok) => {
                const upper = tok.toUpperCase();
                if (knownCodes.has(upper)) {
                    const cb = checkboxes.find((x) => x.value.toUpperCase() === upper);
                    if (cb) cb.checked = true;
                } else if (upper !== "NONE") {
                    custom.push(tok);
                }
            });
            $("ing-allergen-custom").value = custom.join(", ");
        }
        syncAllergenModeVisibility();
    }

    function renderIngredientAllergenCell(ing) {
        if (ing.allergenStatus === "VerifiedNone") {
            return `<span class="badge badge-normal">Không dị nguyên</span>`;
        }
        if (ing.allergenStatus === "Declared") {
            const labels = (ing.declaredAllergenLabels || []);
            if (labels.length > 0) {
                return `<div class="allergen-tags">${labels.map((l) => `<span class="badge badge-danger">${escapeHtml(l)}</span>`).join("")}</div>`;
            }
            return `<span class="badge badge-danger">${escapeHtml(ing.declaredAllergens || "Có dị nguyên")}</span>`;
        }
        return `<span class="badge badge-warn">⚠ Cần kiểm tra</span>`;
    }

    function renderIngredients(list) {
        const tbody = $("ingredients-table-body");
        if (!list.length) {
            tbody.innerHTML = `<tr><td colspan="8" class="empty-row">Chưa có nguyên liệu nào.</td></tr>`;
            return;
        }
        tbody.innerHTML = list.map((i) => `
            <tr>
                <td><strong>${escapeHtml(i.name)}</strong></td>
                <td>${fmtNum(i.energyKcalPer100G)}</td>
                <td>${fmtNum(i.proteinGramsPer100G)}</td>
                <td>${fmtNum(i.fatGramsPer100G)}</td>
                <td>${fmtNum(i.carbohydrateGramsPer100G)}</td>
                <td>${renderIngredientAllergenCell(i)}</td>
                <td class="${Number(i.currentStockGrams) <= 0 ? "stock-zero" : ""}">${fmtNum(i.currentStockGrams, 2)} g</td>
                <td>
                    <div class="actions">
                        <button type="button" class="button button-secondary button-sm" data-action="edit-ing" data-id="${i.id}">Sửa</button>
                        <button type="button" class="button button-secondary button-sm" data-action="stock-ing" data-id="${i.id}">Nhập/Xuất</button>
                        <button type="button" class="button button-secondary button-sm" data-action="history-ing" data-id="${i.id}">Lịch sử (${i.movementCount})</button>
                    </div>
                </td>
            </tr>`).join("");
    }

    async function loadIngredientHistory(ingredientId) {
        if (!canManage() || !ingredientId) return;
        state.selectedIngredientHistoryId = ingredientId;
        const data = await api(`/api/care/nutrition/ingredients/${ingredientId}/movements`);
        $("mov-history-title").textContent = `Lịch sử biến động kho · ${data.ingredient.name}`;
        $("mov-history-meta").textContent = `Tồn kho hiện tại: ${fmtNum(data.ingredient.currentStockGrams, 2)} g · Tổng số phiếu: ${data.ingredient.movementCount}`;
        const tbody = $("movement-history-body");
        if (!data.movements.length) {
            tbody.innerHTML = `<tr><td colspan="5" class="empty-row">Chưa có phiếu nhập/xuất nào cho nguyên liệu này.</td></tr>`;
        } else {
            tbody.innerHTML = data.movements.map((m) => {
                const isIn = m.movementType === "StockIn";
                return `<tr>
                    <td>${fmtDateTime(m.recordedAtUtc)}</td>
                    <td><span class="badge ${isIn ? "badge-normal" : "badge-warn"}">${isIn ? "Nhập kho" : "Xuất kho"}</span></td>
                    <td><strong>${isIn ? "+" : ""}${fmtNum(m.quantityChangeGrams, 2)} g</strong></td>
                    <td>${escapeHtml(m.reason)}</td>
                    <td>${escapeHtml(m.recordedByName)}</td>
                </tr>`;
            }).join("");
        }
        $("movement-history-panel").hidden = false;
    }

    function resetIngredientForm() {
        $("ing-edit-id").value = "";
        $("ing-submit-btn").textContent = "Lưu nguyên liệu";
        $("ing-cancel-btn").hidden = true;
        $("ing-name").value = "";
        $("ing-kcal").value = "";
        $("ing-protein").value = "";
        $("ing-fat").value = "";
        $("ing-carb").value = "";
        populateAllergenFormFields(null);
    }

    // --- Tab 3: Nutrition Targets ---
    async function loadTargets() {
        if (!canManage()) return;
        const overview = await api("/api/care/nutrition/targets");
        state.targetsOverview = overview;
        $("targets-asof-note").textContent = `Tính hiệu lực tại ngày ${fmtDate(overview.asOfDate)}.`;

        const grid = $("active-targets-grid");
        grid.innerHTML = overview.activeByAgeGroup.map((item) => {
            const t = item.activeTarget;
            return `<article class="target-card">
                <div class="target-card-head">
                    <strong>${escapeHtml(item.ageGroupName)}</strong>
                    <span class="badge ${t ? "badge-normal" : "badge-warn"}">${t ? `Từ ${fmtDate(t.effectiveFrom)}` : "Chưa cấu hình"}</span>
                </div>
                <span class="row-detail">${item.minimumCompletedMonths}–${item.maximumCompletedMonths} tháng</span>
                ${t ? `
                    <div><strong>${t.minEnergyKcal} – ${t.maxEnergyKcal}</strong> kcal/ngày</div>
                    <div class="row-detail">P: ${t.minProteinPercent}–${t.maxProteinPercent}% · L: ${t.minFatPercent}–${t.maxFatPercent}% · G: ${t.minCarbohydratePercent}–${t.maxCarbohydratePercent}%</div>
                    <div class="actions"><button type="button" class="button button-secondary button-sm" data-action="edit-target" data-id="${t.id}">Sửa định mức</button></div>
                ` : `<div class="actions"><button type="button" class="button button-sm" data-action="new-target-group" data-group-id="${item.ageGroupId}">Cấu hình ngay</button></div>`}
            </article>`;
        }).join("");

        const tbody = $("targets-history-body");
        if (!overview.history.length) {
            tbody.innerHTML = `<tr><td colspan="8" class="empty-row">Chưa có định mức dinh dưỡng nào.</td></tr>`;
        } else {
            tbody.innerHTML = overview.history.map((t) => `
                <tr>
                    <td><strong>${escapeHtml(t.ageGroupName)}</strong></td>
                    <td>${fmtDate(t.effectiveFrom)}</td>
                    <td>${t.minEnergyKcal} – ${t.maxEnergyKcal}</td>
                    <td>${t.minProteinPercent} – ${t.maxProteinPercent}%</td>
                    <td>${t.minFatPercent} – ${t.maxFatPercent}%</td>
                    <td>${t.minCarbohydratePercent} – ${t.maxCarbohydratePercent}%</td>
                    <td><span class="badge ${t.isActive ? "badge-normal" : "badge-muted"}">${t.isActive ? "Đang hiệu lực" : "Lịch sử / Tương lai"}</span></td>
                    <td><button type="button" class="button button-secondary button-sm" data-action="edit-target" data-id="${t.id}">Sửa</button></td>
                </tr>`).join("");
        }
    }

    function resetTargetForm() {
        $("target-edit-id").value = "";
        $("target-submit-btn").textContent = "Lưu định mức khối";
        $("target-cancel-btn").hidden = true;
        if (state.overview?.today) $("target-effective-from").value = state.overview.today;
        $("target-min-kcal").value = "";
        $("target-max-kcal").value = "";
        $("target-min-p").value = "";
        $("target-max-p").value = "";
        $("target-min-f").value = "";
        $("target-max-f").value = "";
        $("target-min-c").value = "";
        $("target-max-c").value = "";
    }

    async function loadAll(keepSelection = true) {
        showFeedback("");
        const prevMenu = keepSelection ? state.selectedMenuId : null;
        const overview = await api("/api/care/nutrition/overview");
        state.overview = overview;
        if (prevMenu) state.selectedMenuId = prevMenu;

        renderRoleHeader(overview);
        renderAllergenCatalogCheckboxes(overview.allergenCatalog || []);
        syncAllergenModeVisibility();
        populateAgeGroupSelects(overview.ageGroups || []);
        renderMenuSelector();

        const tasks = [loadSelectedMenu()];
        if (canManage()) {
            tasks.push(loadIngredients(), loadTargets());
        }
        await Promise.all(tasks);

        if (canManage() && $("portion-ingredient-rows").children.length === 0) {
            appendIngredientRow();
        }
    }

    // --- Event bindings ---
    $("refresh").addEventListener("click", () => {
        loadAll(true).catch((err) => showFeedback(err.message, true));
    });

    document.querySelectorAll("[data-tab]").forEach((btn) => {
        btn.addEventListener("click", () => switchTab(btn.dataset.tab));
    });

    document.querySelectorAll("[data-switch-tab]").forEach((link) => {
        link.addEventListener("click", (e) => {
            e.preventDefault();
            switchTab(link.dataset.switchTab);
        });
    });

    $("menu-age-group-filter").addEventListener("change", () => {
        renderMenuSelector();
        loadSelectedMenu().catch((err) => showFeedback(err.message, true));
    });

    $("menu-select").addEventListener("change", (e) => {
        state.selectedMenuId = Number(e.target.value);
        updateMenuPager();
        resetPortionForm();
        loadSelectedMenu().catch((err) => showFeedback(err.message, true));
    });

    function stepMenu(delta) {
        const list = state.filteredMenus;
        const idx = list.findIndex((m) => m.id === state.selectedMenuId);
        const next = list[idx + delta];
        if (!next) return;
        state.selectedMenuId = next.id;
        $("menu-select").value = String(next.id);
        updateMenuPager();
        resetPortionForm();
        loadSelectedMenu().catch((err) => showFeedback(err.message, true));
    }

    $("menu-prev")?.addEventListener("click", () => stepMenu(-1));
    $("menu-next")?.addEventListener("click", () => stepMenu(1));

    $("toggle-hide-empty-days")?.addEventListener("change", (e) => {
        state.hideEmptyDays = Boolean(e.target.checked);
        if (state.menuDetail) renderDailyNutritionTable(state.menuDetail);
    });

    $("create-menu-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        try {
            const created = await api("/api/care/nutrition/menus", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({
                    ageGroupId: Number($("new-menu-age-group").value),
                    weekStartsOn: $("new-menu-week").value
                })
            });
            state.selectedMenuId = created.id;
            showFeedback("Đã tạo thực đơn tuần (Bản nháp).");
            await loadAll(true);
            resetPortionForm();
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));

    function renderStudentSubstitutions(detail, editable) {
        const panel = $("menu-substitutions");
        const existing = new Map(detail.substitutions.map(x => [`${x.studentId}/${x.portionId}`, x.dishName]));
        const children = new Map();
        for (const warning of detail.allergyWarnings) {
            if (!children.has(warning.studentId)) children.set(warning.studentId, { name: warning.studentName, items: new Map() });
            for (const item of warning.matchedItems) children.get(warning.studentId).items.set(item.portionId, item);
        }
        panel.hidden = !children.size;
        panel.innerHTML = `<h3>Món thay thế theo học sinh</h3>${Array.from(children, ([studentId, child]) => `
            <div class="allergy-warning-card">
                <h4>${escapeHtml(child.name)}</h4>
                ${Array.from(child.items.values(), item => {
                    const name = existing.get(`${studentId}/${item.portionId}`) || "";
                    return `<p>${fmtShortDay(item.servesOn)} · ${escapeHtml(item.slotLabel)} · Món chung: ${escapeHtml(item.dishName)}</p>
                        ${editable ? `<form data-substitution data-student-id="${studentId}" data-portion-id="${item.portionId}">
                            <label>Món thay thế <input name="dishName" value="${escapeHtml(name)}" maxlength="120" required></label>
                            <button type="submit" class="button button-sm">Lưu món thay</button>
                        </form>` : `<p><strong>Món thay thế:</strong> ${escapeHtml(name || "Chờ dinh dưỡng ghi nhận")}</p>`}`;
                }).join("")}
            </div>`).join("")}`;
    }

    $("menu-substitutions").addEventListener("submit", (event) => window.kmsSubmitOnce(event, async () => {
        const form = event.target.closest("[data-substitution]");
        if (!form) return;
        event.preventDefault();
        const id = state.selectedMenuId;
        try {
            const detail = await api(`/api/care/nutrition/menus/${id}/substitutions`, {
                method: "PUT", headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ studentId: Number(form.dataset.studentId), portionId: Number(form.dataset.portionId),
                    dishName: new FormData(form).get("dishName") })
            });
            if (state.selectedMenuId === id) {
                state.menuDetail = detail;
                renderMenuDetail(detail);
            }
            showFeedback("Đã lưu món thay thế.");
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));

    $("menu-submit-btn").addEventListener("click", async () => {
        if (!state.selectedMenuId) return;
        try {
            await api(`/api/care/nutrition/menus/${state.selectedMenuId}/submit`, { method: "POST" });
            showFeedback("Đã gửi thực đơn cho Ban giám hiệu duyệt.");
            await loadAll(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    $("menu-publish-btn").addEventListener("click", async () => {
        if (!state.selectedMenuId) return;
        try {
            const detail = await api(`/api/care/nutrition/menus/${state.selectedMenuId}/publish`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ publish: true })
            });
            state.menuDetail = detail;
            showFeedback("Đã công bố thực đơn tuần tới giáo viên và phụ huynh thuộc khối.");
            await loadAll(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    $("menu-unpublish-btn").addEventListener("click", async () => {
        if (!state.selectedMenuId) return;
        try {
            const detail = await api(`/api/care/nutrition/menus/${state.selectedMenuId}/publish`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ publish: false })
            });
            state.menuDetail = detail;
            showFeedback("Đã chuyển thực đơn tuần về trạng thái Nháp.");
            await loadAll(true);
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    $("toggle-portion-form")?.addEventListener("click", () => {
        const form = $("portion-form");
        if (!form) return;
        if (form.hidden) {
            resetPortionForm(false);
            form.hidden = false;
            form.scrollIntoView({ behavior: "smooth", block: "nearest" });
        } else {
            resetPortionForm(true);
        }
    });

    $("add-ingredient-row-btn").addEventListener("click", () => appendIngredientRow());

    $("portion-ingredient-rows").addEventListener("input", updatePortionLivePreview);
    $("portion-ingredient-rows").addEventListener("change", updatePortionLivePreview);
    $("portion-ingredient-rows").addEventListener("click", (e) => {
        const rm = e.target.closest("[data-remove-ing-row]");
        if (!rm) return;
        const container = $("portion-ingredient-rows");
        if (container.children.length <= 1) return;
        rm.closest(".ingredient-row").remove();
        syncRemoveRowButtons();
        updatePortionLivePreview();
    });

    $("portion-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        if (!state.selectedMenuId) return;
        const editId = $("portion-edit-id").value;
        const rows = Array.from($("portion-ingredient-rows").querySelectorAll(".ingredient-row"));
        const ingredients = rows.map((r) => ({
            ingredientId: Number(r.querySelector(".ing-row-select").value),
            gramsPerChild: Number(r.querySelector(".ing-row-grams").value)
        }));
        const payload = {
            servesOn: $("portion-date").value,
            slot: $("portion-slot").value,
            dishName: $("portion-dish").value,
            ingredients
        };
        try {
            const detail = editId
                ? await api(`/api/care/nutrition/menus/${state.selectedMenuId}/portions/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                })
                : await api(`/api/care/nutrition/menus/${state.selectedMenuId}/portions`, {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
            state.menuDetail = detail;
            renderMenuDetail(detail);
            resetPortionForm();
            showFeedback(editId ? "Đã cập nhật món ăn và tính lại dinh dưỡng." : "Đã thêm món ăn vào thực đơn tuần.");
            // Refresh overview counts in background
            const ov = await api("/api/care/nutrition/overview");
            state.overview = ov;
            renderMenuSelector();
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("portion-cancel-btn").addEventListener("click", () => resetPortionForm(true));

    // Tab 2 forms
    $("ing-allergen-mode").addEventListener("change", syncAllergenModeVisibility);

    $("ing-search").addEventListener("input", () => {
        loadIngredients().catch((err) => showFeedback(err.message, true));
    });

    $("ingredient-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        const editId = $("ing-edit-id").value;
        const allergenRes = readDeclaredAllergensFromForm();
        if (!allergenRes.ok) {
            showFeedback(allergenRes.error, true);
            return;
        }
        const payload = {
            name: $("ing-name").value,
            energyKcalPer100G: Number($("ing-kcal").value),
            proteinGramsPer100G: Number($("ing-protein").value),
            fatGramsPer100G: Number($("ing-fat").value),
            carbohydrateGramsPer100G: Number($("ing-carb").value),
            declaredAllergens: allergenRes.value
        };
        try {
            if (editId) {
                await api(`/api/care/nutrition/ingredients/${editId}`, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã cập nhật thông tin nguyên liệu.");
            } else {
                await api("/api/care/nutrition/ingredients", {
                    method: "POST",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(payload)
                });
                showFeedback("Đã thêm nguyên liệu mới.");
            }
            resetIngredientForm();
            await Promise.all([loadIngredients(), loadSelectedMenu()]);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("ing-cancel-btn").addEventListener("click", resetIngredientForm);

    $("movement-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        const ingredientId = Number($("mov-ingredient").value);
        const type = $("mov-type").value;
        const rawGrams = Math.abs(Number($("mov-grams").value));
        const delta = type === "out" ? -rawGrams : rawGrams;
        try {
            const res = await api(`/api/care/nutrition/ingredients/${ingredientId}/movements`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({
                    quantityChangeGrams: delta,
                    reason: $("mov-reason").value
                })
            });
            $("mov-grams").value = "";
            $("mov-reason").value = "";
            showFeedback(`Đã ghi phiếu ${type === "out" ? "xuất" : "nhập"} kho ${res.ingredientName}. Tồn hiện tại: ${fmtNum(res.currentStockGrams, 2)} g.`);
            await Promise.all([loadIngredients(), loadIngredientHistory(ingredientId), loadSelectedMenu()]);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));

    // Tab 3 form
    $("target-form").addEventListener("submit", (e) => window.kmsSubmitOnce(e, async () => {
        e.preventDefault();
        const editId = $("target-edit-id").value;
        const payload = {
            targetId: editId ? Number(editId) : null,
            ageGroupId: Number($("target-age-group").value),
            effectiveFrom: $("target-effective-from").value,
            minEnergyKcal: Number($("target-min-kcal").value),
            maxEnergyKcal: Number($("target-max-kcal").value),
            minProteinPercent: Number($("target-min-p").value),
            maxProteinPercent: Number($("target-max-p").value),
            minFatPercent: Number($("target-min-f").value),
            maxFatPercent: Number($("target-max-f").value),
            minCarbohydratePercent: Number($("target-min-c").value),
            maxCarbohydratePercent: Number($("target-max-c").value)
        };
        try {
            await api("/api/care/nutrition/targets", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify(payload)
            });
            showFeedback("Đã lưu định mức dinh dưỡng theo khối.");
            resetTargetForm();
            await Promise.all([loadTargets(), loadSelectedMenu()]);
        } catch (err) {
            showFeedback(err.message, true);
        }
    }));
    $("target-cancel-btn").addEventListener("click", resetTargetForm);

    // Delegated actions
    document.addEventListener("click", async (e) => {
        const btn = e.target.closest("[data-action]");
        if (!btn) return;
        const action = btn.dataset.action;
        const id = Number(btn.dataset.id || 0);

        try {
            if (action === "edit-portion") {
                const portion = (state.menuDetail?.days || [])
                    .flatMap((d) => d.portions)
                    .find((p) => p.id === id);
                if (!portion) return;
                $("portion-edit-id").value = String(portion.id);
                $("portion-date").value = portion.servesOn;
                $("portion-slot").value = portion.slot;
                $("portion-dish").value = portion.dishName;
                $("portion-form").hidden = false;
                $("portion-form-title").textContent = `Chỉnh sửa món: ${portion.dishName}`;
                $("portion-submit-btn").textContent = "Cập nhật món ăn";
                $("portion-cancel-btn").textContent = "Hủy sửa";
                $("portion-cancel-btn").hidden = false;
                $("portion-ingredient-rows").innerHTML = "";
                portion.ingredients.forEach((i) => appendIngredientRow(i.ingredientId, i.gramsPerChild));
                $("portion-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-portion") {
                if (!await window.kmsActionDialog("Bạn chắc chắn muốn xóa món ăn này khỏi thực đơn tuần?", { action: "Xóa" })) return;
                const detail = await api(`/api/care/nutrition/menus/${state.selectedMenuId}/portions/${id}`, {
                    method: "DELETE"
                });
                state.menuDetail = detail;
                renderMenuDetail(detail);
                showFeedback("Đã xóa món ăn khỏi thực đơn.");
                const ov = await api("/api/care/nutrition/overview");
                state.overview = ov;
                renderMenuSelector();
            } else if (action === "edit-ing") {
                const ing = state.ingredients.find((x) => x.id === id);
                if (!ing) return;
                $("ing-edit-id").value = String(ing.id);
                $("ing-name").value = ing.name;
                $("ing-kcal").value = String(ing.energyKcalPer100G);
                $("ing-protein").value = String(ing.proteinGramsPer100G);
                $("ing-fat").value = String(ing.fatGramsPer100G);
                $("ing-carb").value = String(ing.carbohydrateGramsPer100G);
                populateAllergenFormFields(ing);
                $("ing-submit-btn").textContent = "Cập nhật nguyên liệu";
                $("ing-cancel-btn").hidden = false;
                $("ingredient-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "stock-ing") {
                $("mov-ingredient").value = String(id);
                $("mov-grams").focus();
                $("movement-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "history-ing") {
                await loadIngredientHistory(id);
                $("movement-history-panel").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "edit-target") {
                const t = state.targetsOverview?.history?.find((x) => x.id === id);
                if (!t) return;
                $("target-edit-id").value = String(t.id);
                $("target-age-group").value = String(t.ageGroupId);
                $("target-effective-from").value = t.effectiveFrom;
                $("target-min-kcal").value = String(t.minEnergyKcal);
                $("target-max-kcal").value = String(t.maxEnergyKcal);
                $("target-min-p").value = String(t.minProteinPercent);
                $("target-max-p").value = String(t.maxProteinPercent);
                $("target-min-f").value = String(t.minFatPercent);
                $("target-max-f").value = String(t.maxFatPercent);
                $("target-min-c").value = String(t.minCarbohydratePercent);
                $("target-max-c").value = String(t.maxCarbohydratePercent);
                $("target-submit-btn").textContent = "Cập nhật định mức";
                $("target-cancel-btn").hidden = false;
                $("target-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "new-target-group") {
                resetTargetForm();
                $("target-age-group").value = btn.dataset.groupId;
                $("target-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            }
        } catch (err) {
            showFeedback(err.message, true);
        }
    });

    const initialLoad = loadAll(false);
    let menuOpenVersion = 0;
    async function openMenuFromNotice(id) {
        if (!Number.isSafeInteger(id) || id <= 0) return;
        const version = ++menuOpenVersion;
        await initialLoad;
        const detail = await api(`/api/care/nutrition/menus/${id}`);
        if (version !== menuOpenVersion) return;
        if (!state.overview.menus.some(menu => menu.id === id)) {
            state.overview.menus.push({ ...detail, portionCount: detail.days.reduce((count, day) => count + day.portions.length, 0) });
        }
        switchTab("menus");
        $("menu-age-group-filter").value = "";
        state.selectedMenuId = id;
        renderMenuSelector();
        resetPortionForm();
        state.menuDetail = detail;
        renderMenuDetail(detail);
        const panel = $("menu-detail-workspace");
        panel.hidden = false;
        panel.scrollIntoView({ block: "start" });
        const url = new URL(location.href);
        url.searchParams.set("menuId", id);
        history.replaceState(null, "", url);
        showFeedback("");
    }
    const openNoticeMenu = id => openMenuFromNotice(id).catch(err => showFeedback(err.message, true));
    document.addEventListener("kms:open-menu", event => openNoticeMenu(event.detail));
    const linkedMenu = Number(new URLSearchParams(location.search).get("menuId"));
    if (linkedMenu) openNoticeMenu(linkedMenu);
    else initialLoad.catch(err => showFeedback(err.message, true));
})();
