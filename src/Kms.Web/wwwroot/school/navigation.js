(() => {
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
