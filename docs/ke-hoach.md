# Phân công đồ án KMS

Tài liệu BA G10, chương 1 và 2, là cơ sở nghiệm thu. Tiến độ và tiêu chí của từng việc được theo dõi trên GitHub Issues. Kế hoạch bàn giao hiện do Nguyễn Thành Phát và Hà Khải Vinh phối hợp. Bảng dưới đây ghi nhận phần việc đã triển khai của cả nhóm.

| Thành viên | Phần việc triển khai |
|---|---|
| **Nguyễn Thành Phát** (`kimjisoo03011995`) | Đối chiếu BA, ERD và ma trận quyền [#1](https://github.com/kimjisoo03011995/se310-kms-g10/issues/1), kiểm thử bộ dữ liệu demo và CI [#2](https://github.com/kimjisoo03011995/se310-kms-g10/issues/2). |
| **Hà Khải Vinh** (`nxrthstxr`) | Hồ sơ sức khỏe và biểu đồ tăng trưởng WHO [#12](https://github.com/kimjisoo03011995/se310-kms-g10/issues/12), thực đơn và quản lý nguyên liệu [#13](https://github.com/kimjisoo03011995/se310-kms-g10/issues/13). Phụ trách demo camera đã tích hợp. |
| **Huỳnh Đăng Hiệp** (`HuynhHiep213`) | Dashboard và xuất báo cáo Excel/PDF [#16](https://github.com/kimjisoo03011995/se310-kms-g10/issues/16), tích hợp trợ lý ME.AI và MAF vào web KMS [#17](https://github.com/kimjisoo03011995/se310-kms-g10/issues/17). |

## Phạm vi đã tích hợp

Các luồng chính đã vào `main` qua [PR #32](https://github.com/kimjisoo03011995/se310-kms-g10/pull/32). Bản cập nhật đón hộ, trạng thái đọc tin nhắn và chống gửi trùng đã vào `main` qua [PR #34](https://github.com/kimjisoo03011995/se310-kms-g10/pull/34). Build, migration, smoke test và kiểm tra tạo lại dữ liệu demo đã đạt trước khi merge.

| Hạng mục | Phụ trách bàn giao | Ca nghiệm thu |
|---|---|---|
| KMS-01 · Tuyển sinh và phân quyền | Phát | Nhập hồ sơ tại trường hoặc tiếp nhận hồ sơ phụ huynh, duyệt, xếp lớp và cấp tài khoản. Kiểm giới hạn sĩ số và danh sách lớp khi đổi khối tuổi. Kiểm thanh công cụ theo vai trò. |
| KMS-02 · Điểm danh và đón trả | Phát | Kiểm đơn nghỉ, chốt suất ăn và đón bằng QR. Phụ huynh gửi đơn đón hộ và giáo viên đúng lớp nhận thông báo tại **Điểm danh**. Gửi lại cùng đơn và kiểm hệ thống dùng lại hồ sơ. Danh sách đón hộ chuyển trang khi vượt 3 dòng. Trong ngày ghi trên đơn, check-in cho trẻ, đối chiếu CCCD và nhập 4 số cuối để **Xác nhận đã đón** trước 16:00. Kiểm trường hợp chưa check-in, sai ngày hoặc sai thông tin đối chiếu. |
| KMS-03 · Camera | Vinh | Phụ huynh gửi yêu cầu theo khung giờ và giáo viên đúng lớp xử lý. Gửi lại cùng khung giờ của cùng trẻ và camera trước và sau khi duyệt. Kiểm mã yêu cầu giữ nguyên và chỉ có một tác vụ trích xuất khi duyệt. Mở chi tiết và clip qua hai thao tác riêng. Kiểm kho clip, thiết bị, thông báo trong trang và thử lại khi NVR giả lập báo lỗi. |
| KMS-04 · Học phí | Phát | Lập hóa đơn từ dữ liệu suất ăn, ghi nhận thanh toán và mở biên lai. Tài khoản kế toán xem thông báo học phí trong phân hệ, đánh dấu đã đọc và kiểm số đỏ tự ẩn khi về 0. |
| KMS-05 · Sức khỏe và dinh dưỡng | Vinh | Mở hồ sơ và lịch sử đo của trẻ, đối chiếu biểu đồ WHO, kiểm cảnh báo tăng trưởng. Duyệt thực đơn theo tuần trong bộ dữ liệu một tháng. Kiểm món thay thế riêng khi món chung có thành phần trùng dị ứng. Thông báo sức khỏe của y tế nằm trong phân hệ. |
| KMS-06 · Sổ liên lạc và công việc | Phát | Phụ huynh nhắn cho giáo viên ở hồ sơ trẻ. Giáo viên mở **Sổ liên lạc**, kiểm hồ sơ có tin mới nhất được chọn khi chưa chọn trẻ và kiểm số chưa đọc theo từng trẻ. Bấm **Đánh dấu đã đọc** rồi kiểm số giảm và trang vẫn ở phần **Tin nhắn**. Kiểm nhật ký đúng lớp, BGH giao việc và nhân viên gửi tin cho BGH. |
| KMS-07 · Báo cáo | Vinh | Lọc kỳ, khối, lớp và đối chiếu sĩ số, chỉ tiêu lớp, chuyên cần, doanh thu và thể lực giữa giao diện, Excel và PDF. |
| KMS-08 · Trợ lý | Vinh | Kiểm quyền phụ huynh, câu hỏi thường gặp khi chưa cấu hình model và câu trả lời theo chính sách khi dịch vụ đã được cấu hình. |

## Thứ tự bàn giao

1. Phát chuẩn bị dữ liệu chung và chạy xuyên suốt tuyển sinh, điểm danh, bàn giao và học phí. Kiểm thông báo theo từng tài khoản trên máy tính và điện thoại.
2. Vinh kiểm Camera, hồ sơ sức khỏe, thực đơn, báo cáo và trợ lý. Demo Camera dùng clip mô phỏng có watermark. Kiểm đầu ghi thật khi có thiết bị và adapter tương ứng.
3. Hai người kiểm thử chéo, đối chiếu kết quả với dữ liệu demo và ghi kết quả vào [issue nghiệm thu #20](https://github.com/kimjisoo03011995/se310-kms-g10/issues/20).

- [Khởi tạo bộ dữ liệu demo](van-hanh-kms.md#dữ-liệu-demo-dùng-chung)
- [ERD, ma trận quyền và đối chiếu use case](erd-quyen-nghiep-vu.md)
