# Khởi tạo và demo KMS

Các màn hình tuyển sinh, học phí và sổ liên lạc dùng schema hiện tại. Áp dụng [migration MySQL](co-so-du-lieu.md) trước khi tạo tài khoản đầu tiên.

## Dữ liệu demo dùng chung

Tạo database riêng, ví dụ `kms_g10_demo`, bằng MySQL 8.4. Đặt `ConnectionStrings__Kms` trỏ vào database này bằng biến môi trường hoặc cấu hình User Secrets. Tên database dành cho seed kết thúc bằng `_demo` và lệnh seed chạy trong môi trường Development. Chọn mật khẩu demo từ 12 đến 128 ký tự, có chữ hoa, chữ thường, chữ số và ký tự đặc biệt.

```powershell
dotnet tool restore
dotnet ef database update --project src/Kms.Web -- --environment Development
$env:Setup__DemoPassword = Read-Host 'Mật khẩu chung của các tài khoản demo' -MaskInput
try {
    dotnet run --project src/Kms.Web -- --environment Development --Setup:SeedDemo=true
} finally {
    Remove-Item Env:Setup__DemoPassword
}
dotnet run --project src/Kms.Web --urls http://localhost:5080
```

| Tài khoản | Dùng trong demo |
|---|---|
| `g10-bgh` | Duyệt hồ sơ tuyển sinh và yêu cầu camera. Lớp Mầm A còn chỗ, lớp Lá B có sĩ số tối đa 1 và đã đủ chỗ. |
| `g10-gv-a`, `g10-gv-b` | Phụ trách từng lớp tương ứng để kiểm tra phạm vi khi điểm danh, duyệt nghỉ hoặc ghi nhật ký. |
| `g10-baomau` | Bảo mẫu được phân công ở lớp Mầm A. |
| `g10-ph-a`, `g10-ph-b` | Hai gia đình độc lập, lần lượt liên kết Bé An Demo và Bé Bình Demo. Mỗi gia đình có một hồ sơ đang chờ duyệt. |
| `g10-don-ho` | Tài khoản để phụ huynh chọn khi đăng ký đón hộ. Quyền đón có hiệu lực sau khi phụ huynh tạo ủy quyền cho trẻ. |
| `g10-ketoan` | Có biểu phí mẫu 1.000.000 đ học phí và 30.000 đ mỗi ngày ăn. Lập hóa đơn và xác nhận thu ngay trên web. |
| `g10-camera` | Xem tác vụ trích xuất camera đã được ban giám hiệu duyệt. Hai lớp dùng kênh NVR giả lập. |
| `g10-yte` | Nhân viên y tế & dinh dưỡng (`HealthNutritionStaff`). Đã nạp bảng chuẩn WHO-2006/2007 và hồ sơ khám, dị ứng, tiêm chủng, số đo tăng trưởng mẫu tại `/suc-khoe`, cùng 12 nguyên liệu, tồn kho đầu kỳ, 5 định mức khối và 5 thực đơn tuần mẫu tại `/thuc-don` (xem [đối chiếu phép tính tay](dinh-duong-doi-chieu.md)). |

Lệnh chạy lại cùng năm học sẽ bổ sung dữ liệu gốc còn thiếu và giữ kết quả đã nhập. Dùng lại mật khẩu ban đầu cho các tài khoản đã tạo. Muốn chạy lại từ đầu, tạo một database demo mới và áp migration. Mỗi máy có thể chọn database và mật khẩu riêng, cùng dùng tên tài khoản và kịch bản ở trên.

## Tạo tài khoản ban giám hiệu

Trên máy phát triển, đặt `Setup__Username` và `Setup__Password` trong phiên PowerShell đang dùng. Chế độ khởi tạo kết thúc ngay sau khi tạo vai trò và tài khoản. Xóa biến thiết lập rồi chạy web bình thường.

```powershell
$env:Setup__InitializeManagement = 'true'
$env:Setup__Username = 'ban-giam-hieu'
$env:Setup__Password = Read-Host 'Mật khẩu khởi tạo' -MaskInput
try {
    dotnet run --project src/Kms.Web
} finally {
    Remove-Item Env:Setup__InitializeManagement,Env:Setup__Username,Env:Setup__Password
}
dotnet run --project src/Kms.Web --urls http://localhost:5080
```

Tên vai trò mặc định là `SchoolManagement`, `Teacher`, `Caregiver`, `Accountant`, `Guardian`, `CameraTechnician` và `HealthNutritionStaff`. Nếu nhóm cấu hình tên ban giám hiệu riêng, đặt đồng nhất `Attendance__ManagementRole`, `Camera__ManagementRole` và `Care__ManagementRole`. Trong **Tuyển sinh**, ban giám hiệu ghi nhận hồ sơ nhận tại trường, duyệt và xếp lớp. Sau đó chọn trẻ đã xếp lớp trong **Cấp tài khoản phụ huynh**. Hệ thống liên kết tài khoản với trẻ ngay khi cấp.

## Trình tự trình bày

1. **Ban giám hiệu:** năm học tự tính theo mốc 1/9–31/8 và lớp được kế thừa từ năm trước. Danh mục nhóm tuổi dùng số tháng tròn. Khi cần mở thêm lớp, chọn nhóm tuổi và nhập tên lớp. Tạo tài khoản nhân viên rồi chọn lớp và năm học để phân công. Vai trò lấy từ tài khoản.
2. **Tuyển sinh tại trường:** gia đình nộp hồ sơ trực tiếp. Ban giám hiệu chọn **Tiếp nhận hồ sơ tại trường** để ghi nhận thông tin bé, rồi **Duyệt và xếp lớp** để cấp mã trẻ. Sau đó chọn bé trong mục **Cấp tài khoản phụ huynh**. Phụ huynh đăng nhập để xem dữ liệu đã liên kết.
3. **Giáo viên:** mở **Điểm danh**, check-in trẻ rồi chạy luồng đón trả bằng QR. Vào **Sổ liên lạc** để đăng nhật ký hoặc bật cảnh báo sức khỏe. Mở sổ liên lạc ở phiên phụ huynh để nhận thông báo và nhắn lại.
4. **Kế toán:** thêm biểu phí, chọn trẻ và kỳ, nhập số ngày ăn dự kiến rồi lập hóa đơn. Khi kỳ trước có hóa đơn tiền ăn và suất hoàn đã chốt, hệ thống dùng đơn giá của kỳ trước. Xác nhận số tiền thực nhận và mở biên lai. Có thể in biên lai từ trình duyệt.

VietQR chỉ hiển thị khi đã đặt `Billing__BankBin` và `Billing__AccountNumber`. Kế toán nhập mã giao dịch khi xác nhận chuyển khoản. [Đặc tả định dạng VietQR của NAPAS](https://kiemtrabank.com/documents/QR_Format_T%26C_v1.5.2_EN_102022.pdf)

## Quy tắc dữ liệu

- Nhóm tuổi dùng số tháng tròn tại ngày nhập học. Ban giám hiệu cấu hình các khoảng không chồng lấn. Trong mỗi năm học, quá trình duyệt dùng khóa giao dịch để giữ sĩ số khi duyệt đồng thời.
- Hóa đơn kỳ kế tiếp chỉ hoàn từ suất hoàn đã chốt và có dòng tiền ăn ở hóa đơn kỳ trước. Mỗi suất được liên kết tối đa một lần. Tiền hoàn vượt tổng khoản thu cần kế toán xử lý trước khi lập hóa đơn.
- Cảnh báo sức khỏe được lưu ngay khi đăng nhật ký và hiện trên sổ liên lạc đang mở. Tin nhắn dành cho phụ huynh của trẻ và nhân viên đang phụ trách lớp. Các màn hình dùng dữ liệu giả khi ghi hình hoặc trình bày.

## Web Push và tệp nhật ký

Áp dụng migration mới rồi chạy lệnh sau một lần để tạo khóa VAPID của môi trường chạy web. Lưu khóa riêng trong biến môi trường hoặc User Secrets.

```powershell
dotnet run --project src/Kms.Web -- --Push:GenerateKeys=true
```

Đặt `Push__PublicKey`, `Push__PrivateKey` và `Push__Subject`. Trường liên hệ dùng dạng `mailto:dia-chi-lien-he-cua-nhom` hoặc URL HTTPS. Giữ cùng một cặp khóa khi khởi động lại để giữ đăng ký của thiết bị. [WebPush cho .NET](https://www.nuget.org/packages/WebPush/1.0.13)

Phụ huynh đăng nhập, mở **Sổ liên lạc**, bấm **Bật thông báo trên thiết bị** và cấp quyền trong trình duyệt. Kiểm thử bằng HTTPS, hoặc bằng `localhost` trên chính máy chạy web. Khi thử bằng điện thoại qua địa chỉ IP Wi-Fi, dùng HTTPS với chứng chỉ điện thoại tin cậy. Sau khi cấp quyền, đóng trang sổ liên lạc và cho giáo viên đăng cảnh báo sức khỏe ở phiên riêng. Nhấn vào thông báo hệ điều hành để quay lại sổ liên lạc. Trước khi đổi tài khoản trên thiết bị dùng chung, có thể bấm **Tắt thông báo trên thiết bị**. [Điều kiện đăng ký Web Push](https://developer.mozilla.org/en-US/docs/Web/API/PushManager/subscribe)

Sau khi đăng nhật ký, giáo viên có thể đính kèm tối đa năm tệp PDF, JPEG hoặc PNG, mỗi tệp tối đa 3 MB. Tệp nằm trong `App_Data/journal-attachments` và chỉ tải được qua phiên có quyền xem nhật ký của trẻ.
