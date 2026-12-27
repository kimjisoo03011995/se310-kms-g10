# Điểm danh, đón trẻ, đơn nghỉ và suất ăn

Phần của Nguyễn Thành Phát, theo issue #3, #6, #7 và #9. Màn hình responsive mở tại `/attend`. API của module nằm dưới `/api/attendance`.

## Tích hợp với tài khoản và phân lớp

Cần cơ sở dữ liệu đã chạy migration, tài khoản đăng nhập bằng cookie ASP.NET Core Identity và dữ liệu phân lớp. Ticket đăng nhập dùng claim `ClaimTypes.NameIdentifier` chứa ID số của `KmsUser`. Module đăng nhập có thể dùng dịch vụ Identity và cookie `Identity.Application` đã đăng ký ở host. Trang lấy các lớp từ `class_assignments`, trẻ của phụ huynh từ `guardian_students` và quyền đón hộ từ `pickup_delegations`.

Phần thông báo ghi vào bảng `notifications` sau cùng giao dịch xác nhận bàn giao hoặc từ chối. Màn hình đọc mới định kỳ 7 giây. Cấu hình `Attendance__ManagementRole` khớp tên role Ban Giám Hiệu do nhóm tạo. Mặc định là `SchoolManagement`. Hộp thư chung và Web Push thuộc module liên lạc.

Đặt `Attendance__DismissalTime` theo giờ trường, mặc định là 16:00 giờ Việt Nam. Phụ huynh đăng ký đón hộ trước giờ tan học ít nhất 30 phút. Người đón hộ dùng tài khoản đã tồn tại và chỉ chọn trẻ được ủy quyền. Ảnh JPEG/PNG tối đa 2 MB được lưu trong `App_Data/pickup-photos`. Khi triển khai dùng ổ lưu trữ riêng có sao lưu và bảo vệ bộ khóa ASP.NET Data Protection. KMS lưu mã băm phiên QR và bảo vệ số CCCD trước khi ghi DB.

## Kịch bản trình bày ngắn

Khi giáo viên mở web qua `http://localhost:5080` còn phụ huynh mở qua HTTPS, cấu hình `Attendance__PickupQrPublicOrigin` bằng địa chỉ HTTPS mà điện thoại sử dụng, ví dụ `https://192.168.1.50:5443`. Giá trị chỉ gồm giao thức, máy chủ và cổng. KMS dùng địa chỉ này khi tạo hoặc đổi mã QR. Nếu bỏ trống, mã dùng địa chỉ của trang đang mở trên máy giáo viên.

1. Chuẩn bị một lớp, hai trẻ đã xếp lớp, giáo viên phụ trách, phụ huynh và người đón hộ bằng dữ liệu giả. Mở các phiên trình duyệt riêng và đăng nhập trước khi thử quét QR.
2. Giáo viên mở `/attend` và check-in trẻ bằng thân nhiệt. Phụ huynh gửi đơn nghỉ cho trẻ còn lại. Giáo viên duyệt và xem suất ăn trước khi chốt.
3. Phụ huynh đăng ký người đón hộ kèm ảnh trước giờ tan học. Sau giờ tan học giáo viên vào mục **Đón trả trẻ** để web tự hiện mã của lớp. Trên địa chỉ HTTPS được điện thoại tin cậy, người đón vào **Quét mã QR → Quét trực tiếp**, cấp quyền camera và đưa mã vào khung. Web tự nhận mã và mở bước xác nhận trẻ. Có thể dùng ảnh QR trong **Cách quét khác**. Mỗi mã hết hạn sau 5 phút. Khi màn hình đang hiển thị mã, web tự tạo mã tiếp theo. Nút **Ẩn mã QR** dừng việc tự đổi mã trên màn hình đó.
4. Giáo viên chọn đúng yêu cầu, đối chiếu người đón và bấm xác nhận bàn giao. Thử nhánh ảnh không khớp bằng nút từ chối và báo động. Giáo viên phải bấm xác nhận trong 10 phút từ khi yêu cầu đến.
5. Kế toán lấy suất ăn từ các roster đã chốt. Phần này bàn giao bản ghi nguồn cho module tính học phí.

## Hợp đồng suất ăn cho kế toán

Mỗi roster có khóa duy nhất theo `ClassroomId + SchoolDate`. Bản ghi nguồn theo trẻ là `meal_roster_entries` với khóa ghép `MealRosterId + StudentId`, kèm `AttendanceRecordId`, `LeaveRequestId`, `MealsServed` và `IsRefundable`. Kế toán chỉ lấy dòng từ roster có `ClosedAtUtc`. Dùng khóa ghép của dòng nguồn để tham chiếu khoản hoàn tiền, và dùng `SchoolDate` để lọc kỳ.

Điều kiện hoàn tiền được tính theo từng ngày trong đơn nghỉ. Đơn phải được duyệt trước khi chốt danh sách ngày đó, trẻ vắng, và `SubmittedAtUtc` sớm hơn 08:00 theo giờ Việt Nam của chính ngày đó. Đúng 08:00 đã qua hạn cho ngày đầu. Với đơn nhiều ngày, mỗi ngày sau có cutoff riêng. Danh sách báo ăn có thể xem tạm trước khi chốt. Chốt từ 08:00, giữ nguyên bản ghi đã chốt cho kế toán và trả lại mã roster hiện có khi gửi trùng. Trẻ đến muộn vẫn có thể check-in bổ sung khi chưa có đơn nghỉ đã duyệt. Dòng suất ăn đã chốt giữ nguyên để kế toán và nhà bếp có cùng số liệu.

Kiểm thử hồi quy chạy trên MySQL 8.4 trong CI, với dữ liệu tổng hợp. Bao gồm 07:59/08:00, đợt nghỉ nhiều ngày, chốt lại, QR hết hạn hoặc sai lớp, ảnh hoặc quyền đón hộ không hợp lệ, cảnh báo sai ảnh và hai thao tác bàn giao đồng thời.
