# Kiến trúc và công nghệ KMS

## Một ứng dụng web, triển khai theo module

```mermaid
flowchart LR
    B["Desktop Web / Mobile Web"] --> W["ASP.NET Core MVC / Razor + JSON API"]
    W --> S["Dịch vụ nghiệp vụ C#"]
    S --> D["EF Core + MySQL"]
    S --> N["Thông báo lưu DB"]
    N --> R["SignalR / Web Push"]
    S --> Q["Hàng đợi trích xuất"]
    Q --> L["Worker tại trường"]
    L --> V["CCTV / NVR trên LAN"]
    W --> A["Trợ lý quy trình tùy chọn"]
    A --> P["MAF → ME.AI → Model"]
```

| Công nghệ | Cách dùng trong đồ án |
|---|---|
| .NET 10 LTS, C#, ASP.NET Core MVC | Một web host, tổ chức theo module nghiệp vụ. Controller xử lý HTTP và kiểm tra quyền, dịch vụ C# chịu trách nhiệm về quy tắc nghiệp vụ, Razor render trang. JSON API phục vụ màn hình quét QR, thông báo và tương tác cần cập nhật một phần. [.NET Support Policy](https://dotnet.microsoft.com/en-us/platform/support/policy) |
| Bootstrap, JavaScript, QRCoder và ZXing JS | Dùng một giao diện responsive. Giáo viên mở QR trên desktop/tablet, phụ huynh dùng camera điện thoại qua HTTPS. QRCoder sinh hình, ZXing JS đọc mã, máy chủ xác thực token. |
| EF Core 10, MySQL, migrations | Dùng `MySql.EntityFrameworkCore` dòng 10.x tương thích EF Core 10 cho MySQL theo BA. Lưu lịch sử học, giao dịch tài chính, trạng thái và audit. Dùng migration chung, khóa duy nhất, transaction và kiểm soát cập nhật đồng thời. [Provider MySQL trên NuGet](https://www.nuget.org/packages/MySql.EntityFrameworkCore/10.0.12) |
| ASP.NET Core Identity và authorization policy | Gán vai trò BGH, giáo viên/bảo mẫu, phụ huynh, người đón hộ, nhân viên y tế/dinh dưỡng, kế toán, kỹ thuật camera và quản trị. Kiểm quyền theo từng lớp, trẻ, ngày và hồ sơ ở server. Phiên xác thực có cookie bảo mật, chống CSRF trên yêu cầu ghi từ trình duyệt. |
| SignalR và Web Push | SignalR cập nhật màn hình giáo viên/BGH theo lớp hoặc người dùng đã được kiểm quyền. Web Push qua service worker dùng cho cảnh báo trên thiết bị hỗ trợ và đã cấp quyền. Lưu thông báo để người dùng đọc lại. Phát thông báo sau commit, có retry theo id sự kiện. [SignalR authentication và authorization](https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz) |
| Worker C# và FFmpeg | Đưa đơn camera đã duyệt vào hàng đợi có lưu trạng thái. Worker ở LAN trường gọi API/SDK theo mẫu NVR, tạo watermark, tính SHA-256, lưu clip cục bộ và báo kết quả về KMS. |
| Chart.js, ClosedXML, thư viện PDF | Chart.js hiển thị đồ thị tăng trưởng và KPI. ClosedXML tạo `.xlsx`. Chọn thư viện PDF phù hợp giấy phép của dự án và kiểm thử font tiếng Việt. Truy vấn dashboard và báo cáo dùng cùng quy tắc tính. |
| xUnit, GitHub Actions | Kiểm thử quy tắc C# theo dữ liệu biên, integration test với MySQL thật cho migration, unique constraint, phân quyền và transaction. CI chạy restore, build và test với SDK 10. |

## Dữ liệu và hợp đồng giữa các module

| Dữ liệu | Quan hệ và quy tắc |
|---|---|
| `SchoolYear`, `Classroom`, `ClassAssignment`, `EnrollmentApplication`, `Student`, `GuardianStudent` | Lớp thuộc năm học. Giữ lịch sử phân lớp và người phụ trách theo thời gian. Sinh mã `HS[Năm][Khối][4 số]` trong cùng transaction với duyệt hồ sơ và gán lớp. |
| `AttendanceRecord`, `PickupSession`, `PickupDelegation`, `PickupRequest`, `SecurityAlert` | Một bản ghi điểm danh mỗi trẻ/ngày. Phiên của lớp có token ngẫu nhiên và hạn dùng. Đơn đón hộ có phạm vi trẻ và thời gian, có ảnh file riêng. Xác nhận của giáo viên chuyển trạng thái một lần. |
| `CameraRequest`, `ExportJob`, `ViewingAppointment`, `IncidentMinutes` | Mã `CAM-REQ-[Lớp]-[Ngày]-[Số]`. Quản lý trạng thái xét duyệt độc lập với trạng thái job. Lưu mã băm, mã định danh nội bộ của tệp và lịch sử thao tác. |
| `LeaveRequest`, `MealRoster`, `DailyJournal`, `Message`, `Notification` | Chốt suất ăn theo ngày và lớp. Module điểm danh/đơn nghỉ phát dữ liệu đã chốt để quyết toán, gồm ngày, mã trẻ và trạng thái đủ điều kiện. |
| `FeeSchedule`, `FeeInvoice`, `InvoiceLine`, `Payment`, `Receipt` | Một hóa đơn mỗi trẻ/kỳ. Bảng kê tham chiếu kỳ nguồn, đơn giá và ngày được hoàn. Lưu dấu vết đối soát và biên lai. |
| `HealthRecord`, `VaccinationRecord`, `GrowthRecord`, `GrowthReference`, `WeeklyMenu`, `Ingredient` | Lưu lần đo, phiên bản bộ tham chiếu và chỉ số tính tại thời điểm đó. Thực đơn theo khối, khẩu phần và định mức cấu hình. |

Lưu thời điểm theo UTC. Tính ngày nghiệp vụ, 08h00 và hạn ủy quyền theo múi giờ Việt Nam. Tách quyền truy cập file khỏi tên file, lưu ảnh JPG/PNG ngoài web root, kiểm định dạng thực và kích cỡ. Audit ghi người thao tác, thời gian, đối tượng và kết quả, giữ nội dung ảnh và giấy tờ trong kho riêng.

## Quy tắc cần thể hiện được khi demo

- **Đón trả trẻ.** QR lớp xác định phiên và hạn dùng. Server còn kiểm tra tài khoản người quét hoặc quyền đón hộ có phạm vi hẹp, lớp, ngày và trạng thái `CHECKED_IN`. Giáo viên xem chân dung từ hồ sơ ủy quyền và xác nhận bằng mắt. Khi ảnh hoặc người đón không khớp, giáo viên từ chối bàn giao và gửi cảnh báo BGH/phụ huynh. Lưu giờ, người đón và người xác nhận khi chuyển sang `CHECKED_OUT`. Nhập ủy quyền trước giờ tan trường ít nhất 30 phút theo BA.
- **Camera.** BA nêu lưu NVR 30–60 ngày ở quy định chung và 30 ngày ở UC05.1. Dùng 30 ngày mặc định cho demo và cấu hình theo đầu ghi. Mỗi đơn tối đa 60 phút. BGH duyệt, worker xuất clip có watermark, nhà trường hẹn phụ huynh xem tại chỗ và lưu biên bản. NVR và clip ở LAN của trường. Mobile Web hiển thị đơn, phản hồi và lịch hẹn. Với thiết bị chưa xác định, dùng giả lập rõ nhãn và clip tổng hợp để kiểm luồng; nghiệm thu tích hợp thật theo model NVR. Đối chiếu quy định hiện hành trước khi xử lý dữ liệu thật. [Luật 91/2025/QH15](https://vanban.chinhphu.vn/?docid=214590&pageid=27160) · [Nghị định 356/2025/NĐ-CP](https://vanban.chinhphu.vn/?docid=216387&pageid=27160)
- **Học phí.** Khoản phải thu kỳ T+1 bằng học phí cơ sở cộng tiền ăn dự kiến kỳ T+1 và phụ phí, trừ tiền ăn được hoàn kỳ T. Chỉ quyết toán từ dữ liệu điểm danh đã chốt. Đơn nghỉ nhiều ngày được xét riêng từng ngày với mốc gửi trước 08:00 theo giờ Việt Nam. VietQR hỗ trợ chuyển khoản, kế toán chịu trách nhiệm đối soát trạng thái thanh toán theo BA. [Đối chiếu BA và các quy tắc biên](erd-quyen-nghiep-vu.md#quy-tắc-biên-và-quyết-định-chờ-xác-nhận)
- **Tuyển sinh.** KMS xét tuổi tại ngày nhập học, từ đủ 18 tháng đến đúng ngày sinh nhật 6 tuổi. Trẻ đúng 24 tháng thuộc nhóm 24–35 tháng trong bộ mẫu. Dùng bảng sĩ số theo khối đã cấu hình và kiểm lại khi phê duyệt. [Đối chiếu BA và các quy tắc biên](erd-quyen-nghiep-vu.md#quy-tắc-biên-và-quyết-định-chờ-xác-nhận) · [Hướng dẫn của Bộ GD&ĐT về Điều lệ trường mầm non](https://moet.gov.vn/content/tintuc/Lists/News/Attachments/8984/cam-nang-hoi-dap-chinh-sachf.pdf#page=18)
- **Sức khỏe.** Dùng ngày sinh, ngày đo, giới tính và bảng chuẩn WHO theo từng chỉ số. Trong phạm vi dữ liệu 0–60 tháng, BA yêu cầu WFA, HFA, WFH. Từ 61 tháng, dùng bộ tham chiếu WHO 2007 và xác nhận chỉ số thay thế như BMI theo tuổi khi WFH không có trong bộ tham chiếu. Lưu bộ tham chiếu đã dùng, đánh dấu dữ liệu thiếu và chuyển cảnh báo cho nhân viên y tế xác minh. [WHO 0–60 tháng](https://www.who.int/tools/child-growth-standards/) · [WHO 61–228 tháng](https://www.who.int/tools/growth-reference-data-for-5to19-years)
- **Báo cáo.** Thống nhất mẫu xuất Excel/PDF với giảng viên. Ghi nguồn, kỳ, bộ lọc và trạng thái đã chốt của từng số liệu. Kiểm bộ lọc bằng dữ liệu của hai lớp hoặc hai kỳ có kết quả khác nhau.
