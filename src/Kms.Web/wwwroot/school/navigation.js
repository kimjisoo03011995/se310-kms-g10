(() => {
    const pendingForms = new WeakSet();
    window.kmsSubmitOnce = async (event, submit) => {
        const form = event.target;
        event.preventDefault();
        if (pendingForms.has(form)) return;
        pendingForms.add(form);
        try { await submit(); }
        finally { pendingForms.delete(form); }
    };
    let navigatingForms = new WeakSet();
    document.addEventListener("submit", event => {
        if (navigatingForms.has(event.target)) {
            event.preventDefault();
            event.stopImmediatePropagation();
        }
    }, true);
    window.addEventListener("submit", event => {
        const form = event.target;
        const method = event.submitter?.getAttribute("formmethod") || form.getAttribute("method");
        if (!event.defaultPrevented && method?.toLowerCase() === "post")
            navigatingForms.add(form);
    });
    window.addEventListener("pageshow", () => { navigatingForms = new WeakSet(); });
    document.addEventListener("click", event => {
        const trigger = event.target.closest("[data-open-local-dialog]");
        if (!trigger) return;
        const dialog = document.getElementById(trigger.dataset.openLocalDialog);
        if (!(dialog instanceof HTMLDialogElement)) return;
        event.preventDefault();
        if (!dialog.open) dialog.showModal();
    });
    const moduleDialog = document.getElementById("kms-module-notices");
    if (moduleDialog) {
        const content = moduleDialog.querySelector("[data-notice-content]");
        const labels = {
            "/tuyen-sinh": "Tuyển sinh", "/suc-khoe": "Sức khỏe",
            "/attend": "Điểm danh", "/thuc-don": "Thực đơn",
            "/hoc-phi": "Học phí", "/bao-cao": "Báo cáo", "/camera": "Camera"
        };
        const button = (label, action) => {
            const element = document.createElement("button");
            element.type = "button";
            element.className = "kms-dialog-secondary";
            element.textContent = label;
            element.addEventListener("click", action);
            return element;
        };
        const decrement = module => {
            const routes = [module, "/thong-bao"];
            for (const slot of document.querySelectorAll("[data-menu-unread],[data-unread-for]")) {
                if (!routes.includes(slot.dataset.menuUnread || slot.dataset.unreadFor)) continue;
                const count = Math.max(0, (Number(slot.textContent) || 0) - 1);
                slot.textContent = count;
                slot.hidden = count === 0;
                slot.setAttribute("aria-label", count + " thông báo chưa đọc");
            }
        };
        async function openModule(module, buttonOnly) {
            const heading = moduleDialog.querySelector("h2");
            heading.textContent = "Thông báo " + labels[module];
            content.textContent = "Đang tải…";
            moduleDialog.showModal();
            try {
                const response = await fetch("/thong-bao?handler=Module&module=" + encodeURIComponent(module));
                if (!response.ok) throw new Error();
                const data = await response.json();
                if (!moduleDialog.open) return;
                const rows = [...(data.pending || []).map(item => ({
                    title: item.childName, body: "Hồ sơ chờ duyệt",
                    relativeUrl: "/tuyen-sinh#ho-so-" + item.id, pending: true
                })), ...data.items];
                const totalOnly = module === "/thuc-don" || module === "/suc-khoe";
                let page = 1;
                function render() {
                    content.replaceChildren();
                    if (totalOnly && !buttonOnly) {
                        heading.textContent = module === "/thuc-don" ? "Thông báo thực đơn" : "Thông báo Sức khỏe";
                        if (data.unreadCount > 0) {
                            const total = document.createElement("span");
                            total.className = "kms-unread";
                            total.textContent = data.unreadCount;
                            total.setAttribute("aria-label", data.unreadCount + " thông báo chưa đọc");
                            heading.append(" ", total);
                        }
                    }
                    if (!rows.length) { content.textContent = "Chưa có thông báo."; return; }
                    const size = 4;
                    for (const row of rows.slice((page - 1) * size, page * size)) {
                        const item = document.createElement("article");
                        item.className = "kms-notice-item";
                        const title = document.createElement("strong");
                        title.textContent = row.title;
                        const description = document.createElement("p");
                        description.textContent = row.body;
                        item.append(title, description);
                        if (!totalOnly && !buttonOnly && module !== "/camera" && !row.isRead) {
                            const unread = document.createElement("span");
                            unread.className = "kms-unread";
                            unread.textContent = "1";
                            unread.setAttribute("aria-label", row.pending ? "Chờ duyệt" : "Chưa đọc");
                            title.append(" ", unread);
                        }
                        async function markRead() {
                            if (row.isRead || row.pending) return;
                            const tokenForm = document.getElementById("kms-module-notice-token");
                            const values = new FormData(tokenForm);
                            values.set("module", module);
                            values.set("id", row.id);
                            const response = await fetch("/thong-bao?handler=ReadItem", { method: "POST", body: values });
                            if (!response.ok) throw new Error();
                            if ((await response.json()).marked) {
                                decrement(module);
                                data.unreadCount = Math.max(0, data.unreadCount - 1);
                                if (module === "/camera")
                                    document.dispatchEvent(new CustomEvent("kms:camera-notice-read", { detail: data.unreadCount }));
                            }
                            row.isRead = true;
                            render();
                        }
                        if (row.relativeUrl?.startsWith(module + "#") || row.relativeUrl?.startsWith(module + "?") || row.relativeUrl === module) {
                            item.append(button(row.pending ? "Mở hồ sơ" : "Mở mục", async () => {
                                try {
                                    await markRead();
                                    moduleDialog.close();
                                    const target = new URL(row.relativeUrl, location.origin);
                                    const menuId = Number(target.searchParams.get("menuId"));
                                    if (target.pathname === "/thuc-don" && location.pathname === target.pathname && menuId > 0)
                                        document.dispatchEvent(new CustomEvent("kms:open-menu", { detail: menuId }));
                                    else if (target.pathname === "/suc-khoe" && location.pathname === target.pathname &&
                                        target.searchParams.has("studentId"))
                                        document.dispatchEvent(new CustomEvent("kms:open-health-notice", { detail: target.href }));
                                    else if (target.pathname === "/camera" && location.pathname === target.pathname &&
                                        Number(target.searchParams.get("request")) > 0)
                                        document.dispatchEvent(new CustomEvent("kms:open-camera-request", {
                                            detail: Number(target.searchParams.get("request"))
                                        }));
                                    else if (target.href !== location.href)
                                        location.assign(target.href);
                                } catch { description.textContent = "Không mở được thông báo. Hãy thử lại."; }
                            }));
                        }
                        if (!row.pending && !row.isRead) item.append(button("Đánh dấu đã đọc", () => {
                            markRead().catch(() => { description.textContent = "Chưa cập nhật được trạng thái đọc."; });
                        }));
                        content.append(item);
                    }
                    const pages = Math.ceil(rows.length / size);
                    if (pages <= 1) return;
                    const pager = document.createElement("nav");
                    pager.className = "kms-notice-pages";
                    pager.setAttribute("aria-label", "Trang thông báo");
                    for (let number = 1; number <= pages; number++) {
                        const pageButton = button(String(number), () => { page = number; render(); });
                        if (page === number) pageButton.setAttribute("aria-current", "page");
                        const count = rows.slice((number - 1) * size, number * size).filter(row => !row.isRead).length;
                        if (!totalOnly && !buttonOnly && module !== "/camera" && count) {
                            const dot = document.createElement("span");
                            dot.className = "kms-unread";
                            dot.textContent = count;
                            pageButton.append(" ", dot);
                        }
                        pager.append(pageButton);
                    }
                    content.append(pager);
                }
                render();
            } catch { content.textContent = "Không tải được thông báo. Hãy đóng và thử lại."; }
        }
        document.addEventListener("click", event => {
            const trigger = event.target.closest("[data-open-module-notices]");
            if (!trigger) return;
            const module = trigger.dataset.openModuleNotices;
            if (!labels[module]) return;
            event.preventDefault();
            if (!moduleDialog.open) openModule(module, trigger.dataset.noticeCountButtonOnly === "true");
        });
    }
    for (const slot of document.querySelectorAll("[data-unread-for]")) {
        const badge = [...document.querySelectorAll("[data-menu-unread]")]
            .find(item => item.dataset.menuUnread === slot.dataset.unreadFor);
        if (badge && !badge.hidden) {
            slot.textContent = badge.textContent;
            slot.setAttribute("aria-label", badge.getAttribute("aria-label"));
            slot.hidden = false;
        }
    }
    for (const form of document.querySelectorAll("[data-read-module]")) {
        form.hidden = ![...document.querySelectorAll("[data-menu-unread]")].some(
            badge => badge.dataset.menuUnread === form.dataset.readModule && !badge.hidden);
    }
    for (const list of document.querySelectorAll("[data-paged-items], [data-paged-notices]")) {
        const pager = document.createElement("nav");
        pager.className = "kms-notice-pages";
        const title = list.closest("section")?.querySelector("h2")?.textContent.trim();
        pager.setAttribute("aria-label", list.dataset.pageLabel || (title ? "Trang của " + title : "Chuyển trang"));
        const table = list.closest("table");
        if (list.matches("section")) list.append(pager);
        else (table || list).after(pager);
        const size = Number(list.dataset.pageSize) || 5;
        let current = 1;

        const entries = () => [...list.children].filter(row => row.matches(list.dataset.pagedItems || "li"));
        function showPage(page, focus = false) {
            const rows = entries();
            const pages = Math.max(1, Math.ceil(rows.length / size));
            current = Math.min(Math.max(page, 1), pages);
            rows.forEach((row, index) => {
                row.toggleAttribute("data-page-hidden", Math.floor(index / size) + 1 !== current);
            });
            pager.hidden = pages <= 1;
            pager.replaceChildren();
            if (pager.hidden) return;

            function addPage(label, number, disabled = false) {
                const button = document.createElement("button");
                button.type = "button";
                button.textContent = label;
                button.disabled = disabled;
                if (label === String(current)) button.setAttribute("aria-current", "page");
                button.addEventListener("click", () => showPage(number, true));
                pager.append(button);
            }
            addPage("‹ Trước", current - 1, current === 1);
            const first = Math.max(1, Math.min(current - 2, pages - 4));
            for (let number = first; number <= Math.min(pages, first + 4); number++) addPage(String(number), number);
            addPage("Sau ›", current + 1, current === pages);
            if (focus) pager.querySelector("[aria-current]")?.focus();
        }
        function followHash() {
            const id = location.hash.slice(1);
            const index = id ? entries().findIndex(row => row.id === id) : -1;
            showPage(index >= 0 ? Math.floor(index / size) + 1 : current);
            if (index >= 0) document.getElementById(id).scrollIntoView({ block: "start" });
        }
        followHash();
        window.addEventListener("hashchange", followHash);
        new MutationObserver(() => showPage(current)).observe(list, { childList: true });
    }
    const dialog = document.getElementById("kms-action-dialog");
    if (dialog) {
        const form = dialog.querySelector("form");
        const field = dialog.querySelector("label");
        const input = field.querySelector("textarea");
        const cancel = dialog.querySelector("[data-action-cancel]");
        const confirmButton = dialog.querySelector("[data-action-confirm]");
        const error = dialog.querySelector("#kms-action-error");
        cancel.addEventListener("click", () => dialog.close("cancel"));
        input.addEventListener("input", () => { error.hidden = true; });
        form.addEventListener("submit", event => {
            event.preventDefault();
            if (input.required && !input.value.trim()) {
                error.hidden = false;
                input.focus();
                return;
            }
            dialog.close("confirmed");
        });
        window.kmsActionDialog = (title, { reason = false, action = "Xác nhận", fieldLabel = "Lý do", digits = false } = {}) => {
            if (dialog.open) return Promise.resolve(null);
            dialog.querySelector("h2").textContent = title;
            confirmButton.textContent = action;
            field.hidden = input.disabled = !reason;
            input.required = reason;
            field.querySelector("[data-action-field-label]").textContent = fieldLabel;
            input.maxLength = digits ? 4 : 500;
            input.inputMode = digits ? "numeric" : "text";
            error.textContent = digits ? "Nhập đủ bốn số cuối trên giấy tờ." : "Vui lòng nhập lý do.";
            input.value = "";
            error.hidden = true;
            dialog.returnValue = "cancel";
            dialog.showModal();
            (reason ? input : cancel).focus();
            return new Promise(resolve => dialog.addEventListener("close", () => {
                resolve(dialog.returnValue === "confirmed" ? (reason ? input.value.trim() : true) : null);
            }, { once: true }));
        };
    }

    const assignment = document.querySelector("[data-enrollment-assignment]");
    if (assignment) {
        const year = assignment.elements.yearId;
        const room = assignment.elements.roomId;
        const filterRooms = () => {
            for (const option of room.options) {
                if (!option.value) continue;
                option.hidden = option.disabled = option.dataset.year !== year.value;
            }
            if (room.selectedOptions[0]?.disabled) room.value = "";
        };
        year.addEventListener("change", filterRooms);
        filterRooms();
    }

    const syncFilePicker = picker => {
        const input = picker?.querySelector('input[type="file"]');
        const label = picker?.querySelector("[data-file-name]");
        const clear = picker?.querySelector("[data-file-clear]");
        if (!input || !label) return;
        const files = [...(input.files || [])];
        if (files.length === 0) {
            label.textContent = picker.dataset.emptyText || "Chưa chọn tệp nào";
            label.classList.remove("has-file");
            if (clear) clear.hidden = true;
            return;
        }
        label.textContent = files.length === 1 ? files[0].name : `Đã chọn ${files.length} tệp`;
        label.classList.add("has-file");
        if (clear) clear.hidden = false;
    };

    document.addEventListener("change", event => {
        const picker = event.target.closest?.("[data-file-picker]");
        if (picker) syncFilePicker(picker);
    });

    document.addEventListener("click", event => {
        const clearBtn = event.target.closest("[data-file-clear]");
        if (clearBtn) {
            const picker = clearBtn.closest("[data-file-picker]");
            const input = picker?.querySelector('input[type="file"]');
            if (input) {
                input.value = "";
                syncFilePicker(picker);
            }
            return;
        }

        const btn = event.target.closest("[data-toggle-password]");
        if (!btn) return;
        const input = btn.closest(".password-field")?.querySelector("input");
        if (!input) return;
        const show = input.type === "password";
        input.type = show ? "text" : "password";
        const label = show ? "Ẩn mật khẩu" : "Hiện mật khẩu";
        btn.setAttribute("aria-label", label);
        btn.title = label;
        btn.querySelector("use").setAttribute("href", show ? "/school/icons.svg#eye-off" : "/school/icons.svg#eye");
    });

    const header = document.querySelector(".kms-header");
    const toggle = header?.querySelector(".kms-toggle");
    if (!toggle) return;
    const account = header.querySelector(".kms-account");
    const closeMenu = () => toggle.setAttribute("aria-expanded", "false");

    toggle.addEventListener("click", () => {
        account.open = false;
        toggle.setAttribute("aria-expanded", String(toggle.getAttribute("aria-expanded") !== "true"));
    });
    account.addEventListener("toggle", () => {
        if (account.open) closeMenu();
    });
    document.addEventListener("click", event => {
        if (!account.contains(event.target)) account.open = false;
        if (!header.contains(event.target)) closeMenu();
    });
    header.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        if (account.open) {
            account.open = false;
            account.querySelector("summary").focus();
        } else if (toggle.getAttribute("aria-expanded") === "true") {
            closeMenu();
            toggle.focus();
        }
    });
})();
