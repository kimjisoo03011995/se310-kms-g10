# SE310 KMS · Nhóm G10 · UIT

Hệ thống quản lý trường mầm non cho trẻ từ 18 tháng đến 6 tuổi. Nhân viên nhà trường và phụ huynh sử dụng KMS trên web. Người đón hộ được giáo viên xác minh tại cổng mà không cần tài khoản.

Kho mã gồm ứng dụng ASP.NET Core, kế hoạch bàn giao và mã demo seminar. Tiến độ nghiệp vụ được theo dõi trên GitHub Issues.

## Bắt đầu

Cài [.NET SDK 10](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), rồi chạy từ thư mục gốc:

```powershell
dotnet run --project src/Kms.Web --urls http://localhost:5080
```

Mở [trang chủ KMS](http://localhost:5080) hoặc [endpoint kiểm tra hoạt động](http://localhost:5080/health). Để demo bằng tài khoản và dữ liệu mẫu, xem hướng dẫn khởi tạo bên dưới.

- [Phân công, thứ tự tích hợp và nghiệm thu](docs/ke-hoach.md)
- [Kiến trúc, công nghệ, dữ liệu và quy tắc nghiệp vụ](docs/kien-truc.md)
- [ERD, ma trận quyền và đối chiếu use case](docs/erd-quyen-nghiep-vu.md)
- [Schema MySQL, migration và thiết lập dev database](docs/co-so-du-lieu.md)
- [Khởi tạo dữ liệu mẫu và tài khoản demo](docs/van-hanh-kms.md#dữ-liệu-demo-dùng-chung)
- [Thiết kế luồng camera nội bộ và adapter NVR](docs/camera-nvr.md)
- [Báo cáo quản trị, xuất Excel và PDF](docs/bao-cao-kms.md)
- [Thiết kế trợ lý quy trình KMS dùng ME.AI và MAF](docs/tro-ly-kms.md)
- [Demo seminar và thiết kế trợ lý KMS](docs/seminar-ai.md)

## Các luồng đã tích hợp

- BGH xử lý hồ sơ tuyển sinh, xếp lớp, cấp tài khoản phụ huynh và giao việc nội bộ. Các bộ lọc có cả khối tuổi và lớp chỉ liệt kê lớp thuộc khối đã chọn.
- Phụ huynh đăng ký đón hộ trước giờ tan học ít nhất 30 phút. Giáo viên đúng lớp nhận thông báo trong **Điểm danh** và xem danh sách đón hộ theo trang. Trong ngày ghi trên đơn, khi trẻ đã check-in và người đón có mặt, giáo viên đối chiếu CCCD rồi bấm **Xác nhận đã đón**, kể cả trước 16:00.
- **Sổ liên lạc** mở hồ sơ trẻ có tin nhắn đến mới nhất chưa đọc khi người dùng chưa chọn trẻ. Mỗi học sinh có số tin chưa đọc trong danh sách chọn. Giáo viên bấm **Đánh dấu đã đọc** ngay dưới tin nhắn phụ huynh gửi.
- Phụ huynh gửi yêu cầu xem Camera theo khung giờ trong hạn lưu. Giáo viên lớp duyệt hoặc từ chối. Khi trích xuất xong, phụ huynh mở clip đã chia sẻ trong tài khoản. BGH theo dõi yêu cầu và kho clip nội bộ. Bản demo dùng NVR giả lập.
- Biểu mẫu chặn bấm gửi lặp trong lúc xử lý. Đăng ký đón hộ trùng dùng lại đơn đã lưu. Camera dùng lại mã yêu cầu của cùng tài khoản, trẻ, camera và khung giờ, kể cả khi đơn đã được duyệt.
- Nhân viên dinh dưỡng soạn thực đơn tuần theo khối, gửi BGH duyệt và ghi món thay thế theo từng học sinh có cảnh báo dị ứng. Bộ dữ liệu demo có số đo tăng trưởng, thực đơn cả tháng và camera cho ba lớp.
- Báo cáo lọc theo kỳ, khối và lớp. Bảng theo lớp và bản xuất Excel/PDF trình bày sĩ số và chỉ tiêu lớp ở hai cột riêng.
- Thanh công cụ hiển thị mục theo quyền của tài khoản. Kế toán mở thông báo trong **Học phí**, y tế trong **Sức khỏe** và kỹ thuật trong **Camera**. Với các vai trò này, số chưa đọc nằm cạnh nút thông báo của phân hệ và tự ẩn khi về 0. Giáo viên thấy số Camera cần xem trên thanh công cụ và ở **Danh sách đơn**.
- **Trợ lý** dành cho phụ huynh. Câu hỏi thường gặp có câu trả lời soạn sẵn khi chưa cấu hình dịch vụ model.

## Làm việc theo nhóm

Mỗi hạng mục trong kế hoạch có một người phụ trách và một người review. Tạo branch từ `main`, đặt tên theo nghiệp vụ, ví dụ `feature/pickup`, rồi mở pull request kèm mã use case và kết quả kiểm thử. Người phụ trách migration của mỗi hạng mục phối hợp với trưởng nhóm khi thay đổi schema dùng chung.

Dùng dữ liệu tổng hợp khi seed và quay demo. Để API key, mật khẩu và chuỗi kết nối trong biến môi trường hoặc .NET User Secrets. Ảnh, hồ sơ và clip dùng cho nghiệp vụ lưu ngoài cây mã nguồn.
