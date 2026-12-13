# Cơ sở dữ liệu KMS · MySQL và EF Core

`KmsDbContext` quản lý các bảng nghiệp vụ cùng bảng tài khoản, vai trò, claim và token của ASP.NET Core Identity. Mô hình C# và snapshot EF Core là nguồn để sinh migration. Đầu ghi NVR, ảnh chân dung và tệp đính kèm dùng kho tệp riêng. Cơ sở dữ liệu lưu mã tra cứu tệp, loại tệp, kích thước và SHA-256.

## Phạm vi schema

| Phân hệ | Bảng chính và ràng buộc |
|---|---|
| Tài khoản, tuyển sinh, lớp | `users`, `roles`, `user_roles`, `school_years`, `age_groups`, `classrooms`, `class_assignments`, `enrollment_applications`, `students`, `guardian_students` và `student_placements`. Mã trẻ là duy nhất. Lịch sử phân lớp và phân công giáo viên có ngày hiệu lực. |
| Điểm danh, QR và bàn giao | `attendance_records`, `pickup_sessions`, `pickup_delegations`, `pickup_requests`, `pickup_handovers` và `security_alerts`. Mỗi trẻ có tối đa một bản ghi điểm danh mỗi ngày. Mỗi bản ghi điểm danh chỉ có một lượt bàn giao, và yêu cầu được duyệt phải liên kết tới cùng bản ghi. |
| Camera và xử lý sự cố | `camera_devices`, `camera_requests`, `camera_evidence`, `camera_export_jobs`, `viewing_appointments` và `incident_minutes`. Khung giờ sự cố tối đa 60 phút. Mỗi đơn có tối đa một job trích xuất có thể thử lại. |
| Nghỉ phép, suất ăn và học phí | `leave_requests`, `meal_rosters`, `meal_roster_entries`, `fee_schedules`, `fee_invoices`, `invoice_lines`, `payments` và `receipts`. Khóa duy nhất chống sinh hai hóa đơn cùng trẻ/kỳ, hoàn hai lần một suất ăn và phát hành hai biên lai cho cùng thanh toán. Tiền dùng số nguyên chính xác theo VND. |
| Sức khỏe và dinh dưỡng | `health_records`, `student_allergies`, `vaccination_records`, `growth_records`, `growth_references`, `growth_assessments`, `ingredients`, `ingredient_movements`, `nutrition_targets`, `weekly_menus`, `menu_portions` và `menu_portion_ingredients`. Bản đánh giá tăng trưởng tham chiếu dòng chuẩn có phiên bản, chỉ số và trục đo cụ thể. |
| Liên lạc, thông báo và báo cáo | `daily_journals`, `journal_attachments`, `messages`, `notifications` và `audit_events`. Dashboard lấy số liệu trực tiếp từ bảng nghiệp vụ. Dùng audit để lưu lịch sử xuất báo cáo khi nghiệp vụ được triển khai. |

## Áp dụng migration trên máy phát triển

Cài .NET SDK 10 và MySQL 8.4. Tạo database dev và tài khoản ứng dụng có quyền trên riêng database đó. Chọn `utf8mb4` để lưu Unicode. Ví dụ chạy bằng tài khoản quản trị MySQL trên máy dev:

```sql
CREATE DATABASE kms_dev CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
```

Đặt chuỗi kết nối `ConnectionStrings__Kms` trong môi trường hoặc dùng .NET User Secrets khi phát triển. Mật khẩu trong ví dụ là chỗ điền cho máy của bạn.

```powershell
dotnet tool restore
dotnet user-secrets set "ConnectionStrings:Kms" "Server=127.0.0.1;Port=3306;Database=kms_dev;User ID=kms_dev;Password=YOUR_DEV_PASSWORD" --project src/Kms.Web
dotnet ef database update --project src/Kms.Web -- --environment Development
dotnet ef migrations list --project src/Kms.Web -- --environment Development
```

Để xuất schema dạng SQL từ migration, chạy:

```powershell
dotnet ef migrations script 0 --project src/Kms.Web --output kms-schema.sql
```

Chọn đúng database đích khi nhập script. Chạy một trong hai cách trên để tạo schema trên database trống. Quy trình CI khởi động một MySQL riêng để kiểm migration lên, hoàn tác và áp dụng lại.

## Quy tắc cho các PR tiếp theo

- Lưu thời điểm UTC và tính ngày nghiệp vụ theo giờ Việt Nam. Các trường ngày học và kỳ đóng phí dùng `DateOnly`. Kỳ phí lấy ngày đầu tháng.
- Lưu mã băm token QR và trường mã CCCD đã mã hóa theo yêu cầu nghiệp vụ. Migration chỉ tạo cột lưu trữ. Việc băm, mã hóa, cấp quyền xem tệp và kiểm tra phạm vi lớp/trẻ được triển khai tại các service.
- Khi phê duyệt tuyển sinh, bàn giao trẻ và chốt phí, cập nhật những bản ghi liên quan trong cùng transaction. Quy tắc sức chứa lớp, thời hạn ủy quyền, mốc 08h00 và quyền truy cập cần kiểm tra ở lớp nghiệp vụ.
- Dữ liệu chuẩn WHO, nhóm tuổi đã chốt, roles ban đầu và tài khoản demo sẽ được nạp ở bước seed của nhóm. Schema khởi tạo không chứa hồ sơ cá nhân, mật khẩu, ảnh hoặc clip.
- Thay đổi model thì thêm migration mới và commit cả snapshot. Tham khảo [EF Core Managing Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing) và [provider MySQL](https://www.nuget.org/packages/MySql.EntityFrameworkCore/10.0.12).
