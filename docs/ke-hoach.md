# Phân công và kế hoạch bàn giao

Tài liệu BA G10, chương 1 và 2, là cơ sở nghiệm thu. Số thứ tự TV1–TV4 được ghép theo thứ tự thành viên trên bìa vì tài liệu seminar dùng số thay cho tên. Lịch dưới đây tính theo tuần dự án và có thể gắn vào lịch nộp của lớp.

| Thành viên | Phần đồ án phụ trách | Phần seminar |
|---|---|---|
| Nguyễn Phúc Thịnh · TV1 | Nền tảng ASP.NET Core, đăng nhập, phân quyền, tuyển sinh, lớp và giáo viên, CI và điều phối tích hợp. | Mở đầu, `IChatClient`, DI, middleware và function calling, phút 0–6. |
| Nguyễn Thành Phát · TV2 | Điểm danh sáng, QR lớp, đăng ký người đón hộ, đối chiếu ảnh, bàn giao và cảnh báo. Bàn giao dữ liệu điểm danh cho kế toán. | `AIAgent`, session, workflow, MCP và A2A, phút 6–11. |
| Hà Khải Vinh · TV3 | Yêu cầu camera, duyệt, lịch hẹn, adapter NVR và watermark. Tích hợp trợ lý tra cứu KMS, phụ trách mã demo AI. | Chạy hai demo và kết luận, phút 15–30. |
| Huỳnh Đăng Hiệp · TV4 | Học phí, quyết toán suất ăn, VietQR, xác nhận thanh toán, biên lai và báo cáo Excel/PDF. | Soạn và chạy Kahoot, phút 11–15. Hỗ trợ quay video dự phòng. |

## Backlog và tiêu chí nghiệm thu

| Hạng mục | Phụ trách / review | Bàn giao và kiểm thử chính |
|---|---|---|
| KMS-01 · Nền tảng và tuyển sinh · UC01.1 | Thịnh / Phát | Nộp hồ sơ từ mobile hoặc nhập tại trường. Kiểm tuổi theo ngày nhập học, phân khối, gợi ý lớp, kiểm sĩ số khi duyệt, đưa vào danh sách chờ nếu đầy, sinh mã HS duy nhất và kích hoạt tài khoản. Quản lý năm học, giáo viên chủ nhiệm và bảo mẫu. Hai yêu cầu duyệt đồng thời không được vượt sĩ số. |
| KMS-02 · Điểm danh và đón trả · UC03.1 | Phát / Thịnh | Check-in sáng, nhập thân nhiệt, chốt sĩ số báo ăn. Chiều chạy đủ luồng cha mẹ và đón hộ. Kiểm QR hết hạn, quét sai lớp, ủy quyền thiếu ảnh, người đón không hợp lệ, cảnh báo khi đối chiếu sai và chống xác nhận hai lần. Gửi thông báo phụ huynh sau khi DB xác nhận bàn giao. |
| KMS-03 · Camera · UC05.1 | Vinh / Thịnh | Gửi đơn kèm bằng chứng, kiểm thời lượng và hạn lưu, BGH duyệt hoặc từ chối có lý do. Job trích xuất nội bộ, watermark, mã băm, lịch hẹn và biên bản. Kiểm thử trích xuất thất bại và chạy lại, phụ huynh xem được trạng thái đơn của mình. |
| KMS-04 · Thu phí · UC06.1 | Hiệp / Phát | Chốt dữ liệu, tính bù tiền ăn kỳ sau, bảng kê, hóa đơn duy nhất, VietQR, nhận tiền mặt hoặc đối soát chuyển khoản và phát hành biên lai. Chạy lại kỳ không sinh hóa đơn hoặc bù trừ trùng. |
| KMS-05 · Dinh dưỡng, sức khỏe · UC04.2 | Thịnh phụ trách hồ sơ và WHO / Vinh review. Vinh phụ trách thực đơn và kho / Hiệp review | Lưu tiêm chủng, dị ứng, lần khám, chiều cao và cân nặng. Hiển thị biểu đồ và cảnh báo theo bộ tham chiếu hợp lệ. Quản lý thực phẩm và thực đơn tuần theo khối, kiểm kcal và tỷ lệ P:L:G theo cấu hình. Kiểm ca sát mốc 60–61 tháng. |
| KMS-06 · Sổ liên lạc · UC07.1 | Phát phụ trách đơn nghỉ / Hiệp review. Hiệp phụ trách nhật ký, nhắn tin và thông báo / Phát review | Giáo viên duyệt đơn, cập nhật suất ăn. Phụ huynh xem nhật ký ăn, ngủ, vệ sinh, hoạt động và nhắn tin hai chiều. Kiểm mốc 08h00, đơn nhiều ngày và cảnh báo sức khỏe ngay khi có sự kiện. |
| KMS-07 · Dashboard và quản trị · UC08.1 | Hiệp / Thịnh | KPI sĩ số, chuyên cần, doanh thu đã thu và thể lực. Lọc theo kỳ, lớp và khối. Gắn nhãn số liệu tạm tính, xuất Excel/PDF và ghi lịch sử xuất. Mỗi thành viên cung cấp truy vấn báo cáo cho dữ liệu module mình. |
| KMS-08 · Tích hợp ME.AI và MAF | Vinh / Phát | Demo dùng chung tool C# ở hai tầng. Trợ lý KMS trả lời theo chính sách công khai đã duyệt và nhớ ngữ cảnh trong session. Kiểm mất kết nối model, hết hạn session và yêu cầu truy cập thông tin cá nhân. |

## Mốc tích hợp đề xuất

1. **Tuần 1** — Chốt quy tắc còn mơ hồ, ma trận quyền, ERD, sơ đồ use case, DTO và dữ liệu mẫu. Khởi tạo dev DB và đồng bộ migration đầu tiên.
2. **Tuần 2** — Chạy xuyên suốt tuyển sinh, xếp lớp, check-in và bàn giao. Vinh hoàn thành luồng camera với adapter giả lập. Phát và Hiệp thống nhất dữ liệu chốt suất ăn.
3. **Tuần 3** — Tích hợp sổ liên lạc, nghỉ phép, quyết toán, dinh dưỡng và sức khỏe. Dùng dữ liệu do chính luồng nghiệp vụ tạo cho báo cáo và đồ thị.
4. **Tuần 4** — Hoàn tất báo cáo, AI, kiểm thử phân quyền và điện thoại thật. Chạy bàn giao cha mẹ/đón hộ, một báo động, một yêu cầu camera và một kỳ hóa đơn. Tổng duyệt seminar theo mốc 6, 11, 15, 22 và 29 phút.

Một tính năng chỉ được đánh dấu xong khi có giao diện đúng vai trò, dữ liệu lưu được, luồng ngoại lệ đã kiểm thử, pull request có review và kịch bản demo chạy từ dữ liệu mẫu. Biểu mẫu Excel/PDF dùng bản đã chốt với giảng viên. Trích xuất từ thiết bị thật cần đầu ghi, hãng/model và API hoặc SDK tương ứng.
