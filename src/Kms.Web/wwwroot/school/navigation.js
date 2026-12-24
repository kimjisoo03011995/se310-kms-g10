(() => {
    const header = document.querySelector(".kms-header");
    const toggle = header.querySelector(".kms-toggle");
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
