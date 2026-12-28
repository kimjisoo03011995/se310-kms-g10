const reportAge = document.getElementById("report-age-group");
const reportClass = document.getElementById("report-classroom");
const reportClassOptions = Array.from(reportClass.options);

function updateReportClasses() {
    const selected = reportClass.value;
    reportClass.replaceChildren(...reportClassOptions.filter(option =>
        !option.value || !reportAge.value || option.dataset.ageGroup === reportAge.value));
    reportClass.value = Array.from(reportClass.options).some(option => option.value === selected) ? selected : "";
}

reportAge.addEventListener("change", updateReportClasses);
updateReportClasses();
