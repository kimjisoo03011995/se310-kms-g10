# Phân công đồ án KMS

Tài liệu BA G10, chương 1 và 2, là cơ sở nghiệm thu. Tiến độ và tiêu chí của từng việc được theo dõi trên GitHub Issues. Kế hoạch bàn giao hiện do Nguyễn Thành Phát và Hà Khải Vinh phối hợp. Bảng dưới đây ghi nhận phần việc đã triển khai của cả nhóm.

| Thành viên | Phần việc triển khai |
|---|---|
| **Nguyễn Thành Phát** (`kimjisoo03011995`) | Đối chiếu BA, ERD và ma trận quyền [#1](https://github.com/kimjisoo03011995/se310-kms-g10/issues/1), kiểm thử bộ dữ liệu demo và CI [#2](https://github.com/kimjisoo03011995/se310-kms-g10/issues/2). |
| **Hà Khải Vinh** (`nxrthstxr`) | Hồ sơ sức khỏe và biểu đồ tăng trưởng WHO [#12](https://github.com/kimjisoo03011995/se310-kms-g10/issues/12), thực đơn và quản lý nguyên liệu [#13](https://github.com/kimjisoo03011995/se310-kms-g10/issues/13). Phụ trách demo camera đã tích hợp. |
| **Huỳnh Đăng Hiệp** (`HuynhHiep213`) | Dashboard và xuất báo cáo Excel/PDF [#16](https://github.com/kimjisoo03011995/se310-kms-g10/issues/16), tích hợp trợ lý ME.AI và MAF vào web KMS [#17](https://github.com/kimjisoo03011995/se310-kms-g10/issues/17). |

## Phạm vi đã tích hợp

Các thay đổi đã vào `main` qua [PR #32](https://github.com/kimjisoo03011995/se310-kms-g10/pull/32). Job build và job migration, bao gồm smoke test và kiểm tra chạy lại dữ liệu demo, đã đạt trước khi merge.

| Hạng mục | Phụ trách bàn giao | Ca nghiệm thu |
|---|---|---|
| KMS-01 · Tuyển sinh và phân quyền | Phát | Nhập hồ sơ tại trường hoặc tiếp nhận hồ sơ phụ huynh, duyệt, xếp lớp và cấp tài khoản. Kiểm giới hạn sĩ số và danh sách lớp khi đổi khối tuổi. Kiểm thanh công cụ theo vai trò. |
| KMS-02 · Điểm danh và đón trả | Phát | Xin nghỉ, duyệt hoặc nhập lý do từ chối trong trang, chốt suất ăn và đón trẻ bằng QR. Phụ huynh đăng ký người đón hộ, giáo viên đối chiếu danh tính tại cổng và xác nhận bàn giao. Người đón hộ dùng giấy tờ để đối chiếu, không cần tài khoản. |
| KMS-03 · Camera | Vinh | Phụ huynh gửi yêu cầu theo khung giờ và giáo viên đúng lớp xử lý. Hộp chi tiết hiển thị thông tin đơn. Nút xem clip mở riêng. Kỹ thuật kiểm kho clip, thiết bị và thông báo trong trang. BGH theo dõi và quản lý kho nội bộ. Chạy lại tác vụ mô phỏng khi trích xuất lỗi. |
| KMS-04 · Học phí | Phát | Lập hóa đơn từ dữ liệu suất ăn, ghi nhận thanh toán và mở biên lai. Tài khoản kế toán xem thông báo học phí trong phân hệ, đánh dấu đã đọc và kiểm số đỏ tự ẩn khi về 0. |
| KMS-05 · Sức khỏe và dinh dưỡng | Vinh | Mở hồ sơ và lịch sử đo của trẻ, đối chiếu biểu đồ WHO, kiểm cảnh báo tăng trưởng. Duyệt thực đơn theo tuần trong bộ dữ liệu một tháng. Kiểm món thay thế riêng khi món chung có thành phần trùng dị ứng. Thông báo sức khỏe của y tế nằm trong phân hệ. |
| KMS-06 · Sổ liên lạc và công việc | Phát | Kiểm nhật ký và tin nhắn theo lớp, thông báo đúng phân hệ, luồng BGH giao việc và nhân viên gửi tin cho BGH. Kiểm số chưa đọc của tin nhắn đến. |
| KMS-07 · Báo cáo | Vinh | Lọc kỳ, khối, lớp và đối chiếu sĩ số, chỉ tiêu lớp, chuyên cần, doanh thu và thể lực giữa giao diện, Excel và PDF. |
| KMS-08 · Trợ lý | Vinh | Kiểm quyền phụ huynh, câu hỏi thường gặp khi chưa cấu hình model và câu trả lời theo chính sách khi dịch vụ đã được cấu hình. |

## Thứ tự bàn giao

1. Phát chuẩn bị dữ liệu chung và chạy xuyên suốt tuyển sinh, điểm danh, bàn giao và học phí. Kiểm thông báo theo từng tài khoản trên máy tính và điện thoại.
2. Vinh kiểm Camera, hồ sơ sức khỏe, thực đơn, báo cáo và trợ lý. Demo Camera dùng clip mô phỏng có watermark. Kiểm đầu ghi thật khi có thiết bị và adapter tương ứng.
3. Hai người kiểm thử chéo, đối chiếu kết quả với dữ liệu demo và ghi kết quả vào [issue nghiệm thu #20](https://github.com/kimjisoo03011995/se310-kms-g10/issues/20).

- [Khởi tạo bộ dữ liệu demo](van-hanh-kms.md#dữ-liệu-demo-dùng-chung)
- [ERD, ma trận quyền và đối chiếu use case](erd-quyen-nghiep-vu.md)
