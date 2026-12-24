(() => {
    const token = document.querySelector('meta[name="nutrition-token"]')?.content ?? "";

    const state = {
        overview: null,
        activeTab: "menus",
        selectedMenuId: null,
        menuDetail: null,
        ingredients: [],
        selectedIngredientHistoryId: null,
        targetsOverview: null
    };

    const $ = (id) => document.getElementById(id);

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
        const labels = [];
        if (roles.isHealthStaff) labels.push("Nhân viên Y tế / Dinh dưỡng");
        if (roles.isManagement) labels.push("Ban Giám Hiệu");
        if (roles.isAssignedTeacher) labels.push("Giáo viên phụ trách lớp");
        if (roles.isGuardian) labels.push("Phụ huynh");
        const roleText = labels.length > 0 ? labels.join(" · ") : "Tài khoản nội bộ";

        const roleLabel = $("role-label");
        roleLabel.textContent = `Vai trò: ${roleText}`;
        roleLabel.hidden = false;

        $("workspace-date").textContent = `Hôm nay ${fmtDate(overview.today)}`;

        if (roles.canManageHealthRecords) {
            $("workspace-description").textContent =
                "Quản lý thực đơn tuần theo khối, đối chiếu định mức Kcal & P:L:G, kho nguyên liệu và cảnh báo dị ứng toàn trường.";
        } else if (roles.isAssignedTeacher) {
            $("workspace-description").textContent =
                "Chế độ xem thực đơn đã công bố theo khối của lớp phụ trách và cảnh báo dị ứng học sinh trong lớp.";
        } else if (roles.isGuardian) {
            $("workspace-description").textContent =
                "Xem thực đơn tuần đã công bố của khối con bạn và cảnh báo nguyên liệu dị ứng riêng của con.";
        }

        const editable = roles.canManageHealthRecords;
        $("tab-btn-ingredients").hidden = !editable;
        $("tab-btn-targets").hidden = !editable;
        if ($("nav-tab-ingredients")) $("nav-tab-ingredients").hidden = !editable;
        if ($("nav-tab-targets")) $("nav-tab-targets").hidden = !editable;
        $("create-menu-form").hidden = !editable;
        $("portion-form").hidden = !editable;
        $("menu-demand-panel").hidden = !editable;

        if (!$("new-menu-week").value && overview.currentMonday) {
            $("new-menu-week").value = overview.currentMonday;
        }
        if (!$("target-effective-from").value && overview.today) {
            $("target-effective-from").value = overview.today;
        }
    }

    function populateAgeGroupSelects(ageGroups) {
        const filterSel = $("menu-age-group-filter");
        const prevFilter = filterSel.value;
        filterSel.innerHTML = `<option value="">Tất cả khối trong phạm vi</option>` +
            ageGroups.map((g) => `<option value="${g.id}">${escapeHtml(g.name)} (${g.minimumCompletedMonths}–${g.maximumCompletedMonths}t)</option>`).join("");
        if (prevFilter && ageGroups.some((g) => String(g.id) === prevFilter)) {
            filterSel.value = prevFilter;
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

    function renderMenuSelector() {
        const overview = state.overview;
        if (!overview) return;

        const filterGroupId = Number($("menu-age-group-filter").value || 0);
        const menus = (overview.menus || []).filter((m) => !filterGroupId || m.ageGroupId === filterGroupId);

        const select = $("menu-select");
        if (!menus.length) {
            select.innerHTML = "";
            state.selectedMenuId = null;
            $("no-menus-note").hidden = false;
            $("menu-detail-workspace").hidden = true;
            return;
        }

        $("no-menus-note").hidden = true;
        if (!menus.some((m) => m.id === state.selectedMenuId)) {
            state.selectedMenuId = menus[0].id;
        }

        select.innerHTML = menus.map((m) => {
            const status = m.isPublished ? "Đã công bố" : "Nháp";
            return `<option value="${m.id}">${escapeHtml(m.ageGroupName)} · Tuần ${fmtDate(m.weekStartsOn)}–${fmtDate(m.weekEndsOn)} [${status}] (${m.portionCount} món)</option>`;
        }).join("");
        select.value = String(state.selectedMenuId);
    }

    async function loadSelectedMenu() {
        if (!state.selectedMenuId) {
            $("menu-detail-workspace").hidden = true;
            return;
        }
        const detail = await api(`/api/care/nutrition/menus/${state.selectedMenuId}`);
        state.menuDetail = detail;
        renderMenuDetail(detail);
        $("menu-detail-workspace").hidden = false;
    }

    function renderMenuDetail(detail) {
        const editable = canManage();

        $("menu-title").textContent = `Thực đơn ${detail.ageGroupName} · Tuần ${fmtDate(detail.weekStartsOn)} – ${fmtDate(detail.weekEndsOn)}`;
        $("menu-meta").textContent =
            `Người lập: ${detail.createdByName} · Số ngày đã lên món: ${detail.daysWithPortionsCount}/7` +
            (detail.isPublished ? ` · Công bố lúc ${fmtDateTime(detail.publishedAtUtc)}` : " · Chưa công bố (chỉ NV y tế/BGH xem được)");

        const statusBadge = $("menu-status-badge");
        statusBadge.textContent = detail.isPublished ? "Đã công bố" : "Bản nháp";
        statusBadge.className = `badge ${detail.isPublished ? "badge-normal" : "badge-warn"}`;

        $("menu-publish-btn").hidden = !(editable && !detail.isPublished);
        $("menu-unpublish-btn").hidden = !(editable && detail.isPublished);

        // 1. Allergy warning panel (server-filtered by role) + unverified allergen status
        const allergyEl = $("menu-allergy-panel");
        const warnings = detail.allergyWarnings || [];
        const unverified = detail.unverifiedAllergenIngredients || [];
        const needsReview = detail.allergenCheckStatus === "NeedsReview" || unverified.length > 0;
        allergyEl.dataset.hasWarning = String(warnings.length > 0);
        allergyEl.dataset.needsReview = String(needsReview);

        let allergyHtml = "";
        if (!warnings.length && !needsReview) {
            allergyHtml = `<strong>✓ Đã đối chiếu đầy đủ dị nguyên · Không phát hiện cảnh báo dị ứng</strong> đối với các học sinh thuộc phạm vi theo dõi của bạn trong thực đơn tuần này.`;
        } else if (!warnings.length && needsReview) {
            allergyHtml = `<strong>⚠ Cần kiểm tra thông tin dị nguyên</strong> — Hiện chưa phát hiện trùng khớp dị ứng theo tên, nhưng thực đơn còn nguyên liệu chưa khai báo thông tin dị nguyên.`;
        } else {
            const scopeHint = editable
                ? "toàn khối"
                : state.overview?.roles?.isAssignedTeacher
                    ? "lớp bạn đang phụ trách"
                    : "con của bạn";
            allergyHtml = `
                <div><strong>⚠ Cảnh báo dị ứng trong thực đơn (${warnings.length} cảnh báo thuộc phạm vi ${scopeHint}):</strong></div>
                <ul class="allergy-warning-list">
                    ${warnings.map((w) => `
                        <li>
                            <strong>${escapeHtml(w.studentName)} (${escapeHtml(w.studentCode)} · ${escapeHtml(w.classroomName)})</strong>
                            — Dị ứng: <span class="badge badge-danger">${escapeHtml(w.allergen)}</span>
                            ${w.instructions ? `<div class="row-detail">Lưu ý: ${escapeHtml(w.instructions)}</div>` : ""}
                            <div class="row-detail">Trùng trong món: ${w.matchedItems.map((m) =>
                                `${fmtDate(m.servesOn)} (${escapeHtml(m.slotLabel)}) · <strong>${escapeHtml(m.dishName)}</strong> [${escapeHtml(m.ingredientName)} ${fmtNum(m.gramsPerChild)}g · <em>${escapeHtml(m.matchSourceLabel || "Đối chiếu dị nguyên")}</em>]`
                            ).join("; ")}</div>
                        </li>`).join("")}
                </ul>`;
        }

        if (needsReview && unverified.length > 0) {
            allergyHtml += `
                <div class="allergen-review-box">
                    <div><strong>⚠ Cần kiểm tra (${unverified.length} nguyên liệu thiếu thông tin dị nguyên):</strong> ${escapeHtml(detail.allergenCheckSummary || "")}</div>
                    <ul class="allergy-warning-list">
                        ${unverified.map((u) => `
                            <li>
                                <strong>${escapeHtml(u.ingredientName)}</strong>
                                ${u.usedInDishes?.length ? `<span class="row-detail"> — dùng trong: ${escapeHtml(u.usedInDishes.join(", "))}</span>` : ""}
                            </li>`).join("")}
                    </ul>
                </div>`;
        }
        allergyEl.innerHTML = allergyHtml;

        // 2. Weekly average vs NutritionTarget cards
        const target = detail.activeTarget;
        const avg = detail.weeklyAverageTotals;
        const cmp = detail.weeklyAverageComparison;

        $("menu-target-note").textContent = target
            ? `Định mức khối ${detail.ageGroupName} (áp dụng từ ${fmtDate(target.effectiveFrom)}): ${target.minEnergyKcal}–${target.maxEnergyKcal} kcal/ngày · P ${target.minProteinPercent}–${target.maxProteinPercent}% · L ${target.minFatPercent}–${target.maxFatPercent}% · G ${target.minCarbohydratePercent}–${target.maxCarbohydratePercent}%. ${cmp.note || ""}`
            : (cmp.note || "Chưa cấu hình định mức dinh dưỡng hiệu lực cho khối tuổi này.");

        const makeCard = (label, valueText, subText, evalObj, unit) => {
            const st = evalObj?.status || "NoTarget";
            const rangeText = evalObj
                ? `Định mức: ${fmtNum(evalObj.minValue)} – ${fmtNum(evalObj.maxValue)} ${unit}`
                : "Chưa cấu hình định mức";
            return `
                <div class="metric-card" data-status="${escapeHtml(st)}">
                    <span class="metric-label">${label}</span>
                    <span class="metric-value">${valueText}</span>
                    ${subText ? `<span class="metric-target">${subText}</span>` : ""}
                    <span class="metric-target">${rangeText}</span>
                    <div><span class="badge ${statusBadgeClass(st)}">${statusShortLabel(st)}</span></div>
                </div>`;
        };

        $("menu-avg-cards").innerHTML = [
            makeCard("Năng lượng TB / ngày", `${fmtNum(avg.kcal)} kcal`, `Tính trên ${detail.daysWithPortionsCount} ngày có món`, cmp.energyKcal, "kcal"),
            makeCard("Đạm · Protein", `${fmtNum(avg.proteinPercent)}%`, `${fmtNum(avg.proteinGrams)} g / ngày`, cmp.proteinPercent, "%"),
            makeCard("Béo · Lipid", `${fmtNum(avg.fatPercent)}%`, `${fmtNum(avg.fatGrams)} g / ngày`, cmp.fatPercent, "%"),
            makeCard("Bột đường · Glucid", `${fmtNum(avg.carbohydratePercent)}%`, `${fmtNum(avg.carbohydrateGrams)} g / ngày`, cmp.carbohydratePercent, "%")
        ].join("");

        // 3. Daily breakdown table with clear highlighting for BelowMin / AboveMax
        const tbody = $("daily-nutrition-body");
        tbody.innerHTML = detail.days.map((d) => {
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
                return `<td class="${cls}">${mainText} ${badge}${range}</td>`;
            };

            const overallBadge = !hasPortions
                ? `<span class="badge badge-muted">Chưa có món</span>`
                : !dc.hasTarget
                    ? `<span class="badge badge-muted">Chưa có định mức</span>`
                    : dc.allInRange
                        ? `<span class="badge badge-normal">Đạt định mức</span>`
                        : `<span class="badge badge-danger">Ngoài ngưỡng (${dc.outOfRangeCount}/4)</span>`;

            return `<tr>
                <td><strong>${escapeHtml(d.dayOfWeekLabel)}</strong><span class="cell-sub">${fmtDate(d.date)}</span></td>
                <td>${d.portions.length}</td>
                ${renderCell(`${fmtNum(d.totals.kcal)} kcal`, dc.energyKcal, "kcal")}
                ${renderCell(`${fmtNum(d.totals.proteinGrams)}g (${fmtNum(d.totals.proteinPercent)}%)`, dc.proteinPercent, "%")}
                ${renderCell(`${fmtNum(d.totals.fatGrams)}g (${fmtNum(d.totals.fatPercent)}%)`, dc.fatPercent, "%")}
                ${renderCell(`${fmtNum(d.totals.carbohydrateGrams)}g (${fmtNum(d.totals.carbohydratePercent)}%)`, dc.carbohydratePercent, "%")}
                <td>${overallBadge}</td>
            </tr>`;
        }).join("");

        // 4. Populate portion date dropdown for this menu's 7 days
        const dateSelect = $("portion-date");
        const prevDate = dateSelect.value;
        dateSelect.innerHTML = detail.days.map((d) =>
            `<option value="${d.date}">${escapeHtml(d.dayOfWeekLabel)} (${fmtDate(d.date)})</option>`).join("");
        if (prevDate && detail.days.some((d) => d.date === prevDate)) {
            dateSelect.value = prevDate;
        }

        // 5. Render daily portions cards
        const daysGrid = $("days-portions-grid");
        daysGrid.innerHTML = detail.days.map((d) => {
            const portionsHtml = d.portions.length === 0
                ? `<p class="empty-row">Chưa lên món cho ngày này.</p>`
                : d.portions.map((p) => `
                    <div class="portion-card">
                        <div class="portion-card-head">
                            <div>
                                <span class="badge badge-who">${escapeHtml(p.slotLabel)}</span>
                                <strong> ${escapeHtml(p.dishName)}</strong>
                            </div>
                            <span class="row-detail">${fmtNum(p.totals.kcal)} kcal</span>
                        </div>
                        <ul class="portion-ing-list">
                            ${p.ingredients.map((i) =>
                                `<li>${escapeHtml(i.ingredientName)}: <strong>${fmtNum(i.gramsPerChild)} g</strong> (${fmtNum(i.kcal)} kcal · P ${fmtNum(i.proteinGrams)}g · L ${fmtNum(i.fatGrams)}g · G ${fmtNum(i.carbohydrateGrams)}g)</li>`).join("")}
                        </ul>
                        <div class="row-detail">Tỷ lệ món: P ${fmtNum(p.totals.proteinPercent)}% · L ${fmtNum(p.totals.fatPercent)}% · G ${fmtNum(p.totals.carbohydratePercent)}%</div>
                        ${editable ? `<div class="actions">
                            <button type="button" class="button button-secondary button-sm" data-action="edit-portion" data-id="${p.id}">Sửa món</button>
                            <button type="button" class="button button-danger button-sm" data-action="delete-portion" data-id="${p.id}">Xóa</button>
                        </div>` : ""}
                    </div>`).join("");

            return `<article class="day-card">
                <div class="day-card-head">
                    <strong>${escapeHtml(d.dayOfWeekLabel)} · ${fmtDate(d.date)}</strong>
                    <span class="row-detail">${d.portions.length > 0 ? `${fmtNum(d.totals.kcal)} kcal` : "Trống"}</span>
                </div>
                ${portionsHtml}
            </article>`;
        }).join("");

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

    function appendIngredientRow(ingredientId = "", grams = "") {
        const container = $("portion-ingredient-rows");
        const row = document.createElement("div");
        row.className = "ingredient-row";
        row.innerHTML = `
            <select class="ing-row-select" aria-label="Nguyên liệu" required>${buildIngredientOptionsHtml(ingredientId)}</select>
            <input class="ing-row-grams" type="number" step="0.1" min="0.1" max="10000" placeholder="Gram / trẻ" value="${escapeHtml(String(grams))}" aria-label="Định lượng gram mỗi trẻ" required>
            <button type="button" class="button button-danger button-sm" data-remove-ing-row>Xóa</button>`;
        container.appendChild(row);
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

    function resetPortionForm() {
        $("portion-edit-id").value = "";
        $("portion-form-title").textContent = "Thêm món ăn vào thực đơn tuần";
        $("portion-submit-btn").textContent = "Lưu món ăn";
        $("portion-cancel-btn").hidden = true;
        $("portion-dish").value = "";
        $("portion-ingredient-rows").innerHTML = "";
        appendIngredientRow();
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
                    <strong>${escapeHtml(item.ageGroupName)} (${escapeHtml(item.ageGroupCode)})</strong>
                    <span class="badge ${t ? "badge-normal" : "badge-warn"}">${t ? `Từ ${fmtDate(t.effectiveFrom)}` : "Chưa cấu hình"}</span>
                </div>
                <span class="row-detail">Độ tuổi: ${item.minimumCompletedMonths}–${item.maximumCompletedMonths} tháng</span>
                ${t ? `
                    <div><strong>Kcal:</strong> ${t.minEnergyKcal} – ${t.maxEnergyKcal} kcal/ngày</div>
                    <div class="row-detail">P: ${t.minProteinPercent}–${t.maxProteinPercent}% · L: ${t.minFatPercent}–${t.maxFatPercent}% · G: ${t.minCarbohydratePercent}–${t.maxCarbohydratePercent}%</div>
                    <div class="actions"><button type="button" class="button button-secondary button-sm" data-action="edit-target" data-id="${t.id}">Sửa định mức này</button></div>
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
        resetPortionForm();
        loadSelectedMenu().catch((err) => showFeedback(err.message, true));
    });

    $("create-menu-form").addEventListener("submit", async (e) => {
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

    $("add-ingredient-row-btn").addEventListener("click", () => appendIngredientRow());

    $("portion-ingredient-rows").addEventListener("input", updatePortionLivePreview);
    $("portion-ingredient-rows").addEventListener("change", updatePortionLivePreview);
    $("portion-ingredient-rows").addEventListener("click", (e) => {
        const rm = e.target.closest("[data-remove-ing-row]");
        if (!rm) return;
        const container = $("portion-ingredient-rows");
        if (container.children.length <= 1) {
            showFeedback("Món ăn cần có ít nhất một dòng nguyên liệu.", true);
            return;
        }
        rm.closest(".ingredient-row").remove();
        updatePortionLivePreview();
    });

    $("portion-form").addEventListener("submit", async (e) => {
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
    });
    $("portion-cancel-btn").addEventListener("click", resetPortionForm);

    // Tab 2 forms
    $("ing-allergen-mode").addEventListener("change", syncAllergenModeVisibility);

    $("ing-search").addEventListener("input", () => {
        loadIngredients().catch((err) => showFeedback(err.message, true));
    });

    $("ingredient-form").addEventListener("submit", async (e) => {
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
    });
    $("ing-cancel-btn").addEventListener("click", resetIngredientForm);

    $("movement-form").addEventListener("submit", async (e) => {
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
    });

    // Tab 3 form
    $("target-form").addEventListener("submit", async (e) => {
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
    });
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
                $("portion-form-title").textContent = `Chỉnh sửa món: ${portion.dishName}`;
                $("portion-submit-btn").textContent = "Cập nhật món ăn";
                $("portion-cancel-btn").hidden = false;
                $("portion-ingredient-rows").innerHTML = "";
                portion.ingredients.forEach((i) => appendIngredientRow(i.ingredientId, i.gramsPerChild));
                $("portion-form").scrollIntoView({ behavior: "smooth", block: "nearest" });
            } else if (action === "delete-portion") {
                if (!window.confirm("Bạn chắc chắn muốn xóa món ăn này khỏi thực đơn tuần?")) return;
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

    loadAll(false).catch((err) => showFeedback(err.message, true));
})();
