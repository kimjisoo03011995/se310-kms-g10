# Báo cáo quản trị, xuất Excel và PDF (#16)

> **Issue:** `#16` — `[G10-16] Dashboard, Excel và PDF theo kỳ báo cáo` (UC08.1)  
> **Phụ trách:** Huỳnh Đăng Hiệp (`HuynhHiep213`) · **Review:** Nguyễn Thành Phát

## 1. Phân quyền và tuyến đường

- Màn hình quản trị: `/bao-cao` (`Reports.cshtml` / `Reports.cshtml.cs`).
- Tải tệp theo bộ lọc đang chọn: `/bao-cao?handler=Excel&Period=...&AgeGroupId=...&ClassroomId=...` và `/bao-cao?handler=Pdf&...`.
- Chỉ tài khoản thuộc vai trò **Ban giám hiệu** (`SchoolManagement`) và **Kế toán** (`Accountant`) mới xem và xuất được; các vai trò khác nhận `403 Forbid`.

## 2. Nguồn số liệu và quy tắc `Tạm tính`

| Chỉ tiêu | Bảng nguồn | Điều kiện gắn nhãn `Tạm tính` |
|---|---|---|
| Sĩ số | `student_placements`, `classrooms`, `school_years` | Chỉ tính lớp thuộc năm học giao với kỳ báo cáo (`StartsOn <= monthEnd && EndsOn >= month`) |
| Chuyên cần | `attendance_records`, `meal_rosters` | Kỳ chưa kết thúc hoặc còn ngày có điểm danh chưa chốt `meal_rosters.ClosedAtUtc` |
| Doanh thu đã thu | `fee_invoices`, `payments` | Kỳ chưa kết thúc hoặc còn hóa đơn `Unpaid` trong kỳ |
| Thể lực WHO | `growth_records`, `growth_assessments`, `student_placements` | Đối chiếu phân lớp tại đúng ngày đo `MeasuredOn` (không cộng trùng khi chuyển lớp giữa kỳ); tạm tính nếu chưa đo đủ sĩ số trong kỳ |

Mỗi lượt tải Excel (`.xlsx`, `ClosedXML`) và PDF (`.pdf`, `QuestPDF` Community) đều ghi nhận lịch sử vào bảng `audit_events` (`report.export.excel`, `report.export.pdf`, `ResourceType = "Report"`, `ResourceKey = "{yyyy-MM}|g:{ageGroupId}|c:{classroomId}"`).

## 3. Kiểm thử

```powershell
dotnet build src/Kms.Web --configuration Release
dotnet ef migrations has-pending-model-changes --project src/Kms.Web --configuration Release --no-build
dotnet run --project tests/Kms.Reports.Smoke --configuration Release
```
