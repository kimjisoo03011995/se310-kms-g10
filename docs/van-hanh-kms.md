# Khởi tạo và demo KMS

Các màn hình tuyển sinh, học phí và sổ liên lạc dùng schema hiện tại. Áp dụng [migration MySQL](co-so-du-lieu.md) trước khi tạo tài khoản đầu tiên.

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

Tên vai trò mặc định là `SchoolManagement`, `Teacher`, `Caregiver`, `Accountant` và `Guardian`. Nếu nhóm cấu hình tên ban giám hiệu riêng, đặt đồng nhất `Attendance__ManagementRole` và `Camera__ManagementRole`. Tạo tài khoản nhân viên và phân lớp trong mục **Tuyển sinh**. Phụ huynh tự đăng ký ở màn hình đăng nhập, rồi liên kết với trẻ khi hồ sơ được duyệt.

## Trình tự trình bày

1. **Ban giám hiệu:** tạo năm học, nhóm tuổi, lớp và tài khoản giáo viên, sau đó phân công giáo viên vào lớp. Có thể thiết lập hai hồ sơ cho lớp sĩ số 1 để minh họa danh sách chờ.
2. **Phụ huynh:** đăng ký, nộp hồ sơ và đính kèm giấy khai sinh giả nếu cần. Ban giám hiệu mở hồ sơ và duyệt. Khi duyệt, hệ thống cấp mã trẻ và gắn trẻ vào lớp cùng tài khoản phụ huynh.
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
