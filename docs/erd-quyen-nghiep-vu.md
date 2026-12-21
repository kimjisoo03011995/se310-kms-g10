# ERD, ma trận quyền và đối chiếu use case KMS

Tài liệu mô tả schema từ EF Core và phạm vi quyền ở web KMS. Nguyễn Thành Phát phụ trách tài khoản, tuyển sinh, điểm danh, đơn nghỉ, sổ liên lạc và học phí. Hà Khải Vinh phụ trách camera, sức khỏe và dinh dưỡng. Huỳnh Đăng Hiệp phụ trách báo cáo và trợ lý. Xem bộ tài khoản và lớp mẫu trong [hướng dẫn demo](van-hanh-kms.md#dữ-liệu-demo-dùng-chung).

## ERD và ràng buộc

Mỗi bảng dưới đây dùng `Id` làm khóa chính, trừ các khóa ghép hoặc khóa dùng chung nêu ở bảng ràng buộc. Các đường nối thể hiện khóa ngoại chính của nghiệp vụ. Tên cột, khóa kiểm toán và khóa ngoại bổ sung nằm trong [KmsDbContext](../src/Kms.Web/Data/KmsDbContext.cs) và [migration](../src/Kms.Web/Data/Migrations).

### Tài khoản, tuyển sinh và lớp

```mermaid
erDiagram
    users ||--o{ user_roles : has
    roles ||--o{ user_roles : grants
    users ||--o{ enrollment_applications : submits_or_guards
    stored_files o|--o{ enrollment_applications : verifies_birth
    school_years ||--o{ enrollment_applications : receives
    school_years ||--o{ classrooms : contains
    age_groups ||--o{ classrooms : classifies
    classrooms ||--o{ class_assignments : has_staff
    users ||--o{ class_assignments : assigned
    enrollment_applications o|--o| students : approves
    students ||--o{ student_placements : placed
    classrooms ||--o{ student_placements : enrolls
    students ||--o{ guardian_students : has_guardian
    users ||--o{ guardian_students : guards
```

### Điểm danh, nghỉ phép, đón trẻ và học phí

```mermaid
erDiagram
    students ||--o{ attendance_records : attends
    classrooms ||--o{ attendance_records : records
    classrooms ||--o{ pickup_sessions : issues
    guardian_students ||--o{ pickup_delegations : authorizes
    stored_files ||--o{ pickup_delegations : portrait
    attendance_records ||--o{ pickup_requests : receives
    pickup_sessions ||--o{ pickup_requests : validates
    pickup_delegations o|--o{ pickup_requests : permits
    attendance_records ||--o| pickup_handovers : completes
    pickup_requests o|--o{ security_alerts : raises
    guardian_students ||--o{ leave_requests : requests
    classrooms ||--o{ meal_rosters : closes
    meal_rosters ||--o{ meal_roster_entries : contains
    students ||--o{ meal_roster_entries : receives
    attendance_records o|--o{ meal_roster_entries : records
    leave_requests o|--o{ meal_roster_entries : excuses
    age_groups ||--o{ fee_schedules : prices
    fee_schedules ||--o{ fee_invoices : applies
    students ||--o{ fee_invoices : billed
    fee_invoices ||--o{ invoice_lines : itemizes
    meal_roster_entries o|--o| invoice_lines : refunds
    fee_invoices ||--o{ payments : receives
    payments ||--o| receipts : documents
```

### Camera và sổ liên lạc

```mermaid
erDiagram
    classrooms ||--o{ camera_devices : contains
    camera_devices ||--o{ camera_requests : concerns
    students ||--o{ camera_requests : concerns
    camera_requests ||--o{ camera_evidence : contains
    stored_files ||--o{ camera_evidence : holds
    camera_requests ||--o| camera_export_jobs : exports
    stored_files o|--o{ camera_export_jobs : clip
    camera_requests ||--o{ viewing_appointments : schedules
    camera_requests ||--o| incident_minutes : closes
    stored_files o|--o{ incident_minutes : signed_document
    students ||--o{ daily_journals : has
    classrooms ||--o{ daily_journals : publishes
    daily_journals ||--o{ journal_attachments : includes
    stored_files ||--o{ journal_attachments : holds
    students ||--o{ messages : subject
    users ||--o{ messages : sends_or_receives
    users ||--o{ notifications : receives
    users ||--o{ journal_push_devices : registers
    journal_push_devices ||--o{ journal_push_deliveries : delivers
    notifications ||--o{ journal_push_deliveries : distributes
    users o|--o{ audit_events : acts
```

### Chăm sóc, dinh dưỡng và báo cáo

```mermaid
erDiagram
    students ||--o{ health_records : examined
    students ||--o{ student_allergies : has
    students ||--o{ vaccination_records : receives
    students ||--o{ growth_records : measured
    growth_records ||--o{ growth_assessments : evaluates
    growth_references ||--o{ growth_assessments : compares
    age_groups ||--o{ nutrition_targets : sets
    age_groups ||--o{ weekly_menus : plans
    weekly_menus ||--o{ menu_portions : includes
    menu_portions ||--o{ menu_portion_ingredients : uses
    ingredients ||--o{ menu_portion_ingredients : supplies
    ingredients ||--o{ ingredient_movements : inventories
```

Báo cáo được thiết kế lấy sĩ số từ phân lớp, chuyên cần từ điểm danh, số thực thu từ giao dịch đã xác nhận và thể lực từ đánh giá tăng trưởng. Nguồn đối chiếu là các bảng nghiệp vụ. Nhật ký lượt xuất dùng `audit_events` theo thiết kế. Giao diện và quy trình xuất được nghiệm thu riêng trong #16.

| Nhóm dữ liệu | Chủ trì | Khóa ghép, khóa dùng chung và ràng buộc duy nhất chính |
|---|---|---|
| Tài khoản và tệp | Phát cho Identity, từng module quản lý tệp của mình | `user_roles(UserId, RoleId)` là PK ghép. Tên đăng nhập đã chuẩn hóa, tên role đã chuẩn hóa và `stored_files.StorageKey` là duy nhất. |
| Tuyển sinh và lớp | Phát | `class_assignments(ClassroomId, StaffUserId, StartsOn)` và `guardian_students(StudentId, GuardianUserId)` là PK ghép. Duy nhất theo mã năm học, mã nhóm tuổi, `classrooms(SchoolYearId, Code)`, mã trẻ, hồ sơ nhập học đã liên kết với trẻ và `student_placements(StudentId, StartsOn)`. |
| Điểm danh và bàn giao | Phát | `pickup_handovers.AttendanceRecordId` vừa là PK vừa là FK. Duy nhất theo `attendance_records(StudentId, SchoolDate)` và `pickup_sessions.TokenHash`. Ủy quyền tham chiếu cặp trẻ và phụ huynh trong `guardian_students`. |
| Đơn nghỉ, suất ăn và học phí | Phát | `meal_roster_entries(MealRosterId, StudentId)` là PK ghép. Duy nhất theo lớp và ngày của roster, nhóm tuổi và kỳ hiệu lực của biểu phí, trẻ và tháng của hóa đơn, bản ghi nguồn hoàn tiền, mã giao dịch và biên lai cho mỗi thanh toán. |
| Camera | Vinh | `camera_evidence(CameraRequestId, StoredFileId)` là PK ghép. `incident_minutes.CameraRequestId` vừa là PK vừa là FK. Duy nhất theo cặp đầu ghi và kênh, mã yêu cầu và tác vụ xuất của mỗi yêu cầu. |
| Sổ liên lạc và Web Push | Phát | `journal_attachments(DailyJournalId, StoredFileId)` là PK ghép. Duy nhất theo trẻ và ngày nhật ký, người nhận và mã sự kiện, endpoint thiết bị và cặp thiết bị với thông báo. |
| Sức khỏe, dinh dưỡng và báo cáo | Vinh phụ trách sức khỏe và dinh dưỡng. Hiệp phụ trách báo cáo. | `growth_assessments(GrowthRecordId, Indicator)` và `menu_portion_ingredients(MenuPortionId, IngredientId)` là PK ghép. Duy nhất theo trẻ và dị ứng, trẻ và mũi tiêm, phiên bản và trục WHO, tên nguyên liệu, khối và tuần thực đơn. Báo cáo dùng các khóa của dữ liệu nguồn. |

## Ma trận quyền

| Vai trò | Đọc | Ghi và phạm vi |
|---|---|---|
| Chưa đăng nhập | Trang chủ, đăng nhập và đăng ký phụ huynh | Tạo tài khoản phụ huynh qua Identity. API và trang nghiệp vụ yêu cầu đăng nhập. |
| Ban giám hiệu | Danh sách hồ sơ tuyển sinh và hồ sơ camera toàn trường | Duyệt, từ chối, xếp lớp, tạo nhân viên và phân công lớp. Với camera, duyệt yêu cầu, đặt lịch, lập biên bản và truy cập clip nội bộ theo vai trò. |
| Giáo viên và bảo mẫu đã phân công | Trẻ, nhật ký và yêu cầu đón/nghỉ thuộc lớp phụ trách; camera trong phạm vi lớp | Điểm danh, chốt suất ăn, duyệt nghỉ, xác nhận bàn giao, đăng nhật ký và nhắn với phụ huynh của trẻ. Kiểm ngày phân công, ngày xếp lớp và trạng thái từng hồ sơ. Thao tác camera áp dụng [ma trận riêng](camera-nvr.md#3-ma-trận-phân-quyền-theo-vai-trò-và-phạm-vi-dữ-liệu). |
| Phụ huynh | Hồ sơ do tài khoản đứng tên, trẻ được liên kết, nhật ký, tin nhắn, hóa đơn và tình trạng đơn camera của trẻ | Gửi hồ sơ và đơn nghỉ, gửi tin nhắn hoặc yêu cầu camera của trẻ. Quét QR và tạo ủy quyền cần quyền đón trong liên kết. Tệp nhật ký và giấy khai sinh tải qua endpoint đã kiểm quyền. |
| Người đón hộ | Trẻ và ủy quyền hợp lệ trong thời gian được phép | Quét QR cho đúng trẻ, lớp và phiên khi có hiệu lực. |
| Kế toán | Bảng kê phí, hóa đơn và thanh toán | Cấu hình biểu phí, chốt hóa đơn, xác nhận số thực nhận và phát hành biên lai. Người nhận hóa đơn xem theo liên kết phụ huynh với trẻ. |
| Kỹ thuật camera | Thiết bị, tác vụ và clip nội bộ theo ma trận camera | Vận hành thiết bị và retry tác vụ. Quyết định duyệt hồ sơ thuộc ban giám hiệu. |
| Nhân viên y tế và dinh dưỡng | Dự kiến xem hồ sơ, chỉ số hoặc thực đơn theo phạm vi được phân công | Dự kiến chỉ cập nhật nghiệp vụ được giao. Vinh nghiệm thu quyền thực tế trong #12 và #13. |
| Quản trị hệ thống | Truy cập cấu hình triển khai được giao | Khởi tạo tài khoản và vai trò hoặc quản lý cấu hình ngoài web bằng quyền vận hành. |

## Quy tắc biên và quyết định chờ xác nhận

| Trường hợp | Quy tắc đang dùng | Việc cần xác nhận và người phụ trách |
|---|---|---|
| 24 tháng và ngày tròn 6 tuổi | Bộ mẫu xếp 18–23, 24–35, 36–47, 48–59 và 60–72 tháng tròn. Đúng 24 tháng vào khoảng 24–35. Ngày nhập học là ngày bắt đầu năm học hoặc ngày hiện tại nếu năm đã bắt đầu. Trẻ đúng ngày tròn 6 tuổi được nhận trong bộ mẫu. | **Phát.** Xác nhận BA dùng giới hạn ngày sinh nhật hay hết tháng tuổi 72. Mã hiện tại đếm tháng tròn nên tháng tuổi 72 kết thúc khi trẻ tròn 73 tháng. |
| 07:59, đúng 08:00 và nghỉ nhiều ngày | Tính riêng từng ngày theo giờ Việt Nam. Đủ điều kiện khi đơn gửi trước 08:00 ngày đó, được duyệt trước khi chốt, trẻ vắng và bản chốt có liên kết đúng đơn. Đúng 08:00 không đủ điều kiện cho ngày đó. Bản chốt giữ nguyên khi cập nhật sau giờ. | **Phát.** Quy ước triển khai có kiểm thử biên [trong smoke test](../tests/Kms.Attendance.Smoke/Program.cs). |
| Hạn lưu NVR | Bộ demo dùng 30 ngày và kiểm cửa sổ tối đa 60 phút mỗi yêu cầu. Với đầu ghi khác, thời hạn đọc từ thiết bị đã cấu hình. | **Vinh.** Đối chiếu cấu hình và giới hạn thực tế khi có đầu ghi, ghi kết quả trong #20. [Đặc tả camera](camera-nvr.md) |
| Chuyển bộ WHO ở 60–61 tháng | Thiết kế giữ nguồn, phiên bản và loại chỉ số trên từng kết quả. Đề xuất dùng bộ WHO Child Growth Standards cho 0–60 tháng và WHO 2007 từ mốc dữ liệu 61 tháng. Khi bộ sau không có cân nặng theo chiều cao, đưa BMI theo tuổi ra thành chỉ số riêng. | **Vinh.** Chốt ánh xạ chỉ số, đơn vị tuổi theo bảng nhập và ngưỡng cảnh báo với giảng viên trước khi nghiệm thu #12. [WHO Child Growth Standards](https://www.who.int/tools/child-growth-standards) · [WHO Growth Reference 5–19 Years](https://www.who.int/tools/growth-reference-data-for-5to19-years/indicators) |
| Biểu mẫu báo cáo | Thiết kế báo cáo lấy số liệu từ bản ghi nghiệp vụ theo lớp và kỳ, đánh dấu dữ liệu tạm tính. | **Hiệp.** Xác nhận mẫu Excel/PDF và quyền xuất với giảng viên trong #16. |

## Đối chiếu bảy use case và dữ liệu demo

Mã use case và phạm vi dưới đây lấy từ [kế hoạch G10 trong repo](ke-hoach.md) và tài liệu kiến trúc. Đối chiếu từng nhánh với sơ đồ BA gốc là phần còn chờ tệp nguồn của nhóm.

| Use case | Luồng cần kiểm | Dữ liệu và bằng chứng hiện có |
|---|---|---|
| UC01.1 Tuyển sinh | Gửi hồ sơ → duyệt → kiểm tuổi, xếp lớp, cấp mã hoặc vào danh sách chờ | Hai hồ sơ demo, một lớp còn chỗ và một lớp đã đủ sĩ số. Màn hình `/tuyen-sinh`. |
| UC03.1 Điểm danh và đón trả | Check-in, quét QR, xác thực người đón và bàn giao hoặc cảnh báo | Hai lớp, hai gia đình riêng và tài khoản đón hộ. Màn hình `/attend` và smoke test. |
| UC04.2 Sức khỏe và dinh dưỡng | Ghi số đo, tham chiếu WHO, lập thực đơn theo khối | Bé An Demo và Bé Bình Demo thuộc hai nhóm tuổi. Vinh cung cấp số đo, bộ WHO và khẩu phần khi nghiệm thu. |
| UC05.1 Camera | Gửi đơn, duyệt, trích clip có watermark, hẹn xem và ghi biên bản | Hai kênh NVR giả lập, tài khoản BGH và kỹ thuật. Màn hình `/camera` và smoke test camera. |
| UC06.1 Học phí | Chốt suất ăn, tạo hóa đơn, hoàn tiền ăn kỳ trước, ghi nhận thu | Biểu phí cho các nhóm tuổi và tài khoản kế toán. Màn hình `/hoc-phi`. |
| UC07.1 Sổ liên lạc | Đơn nghỉ, chốt suất ăn, nhật ký và tin nhắn giữa đúng các vai trò | Hai cặp lớp và gia đình để thử chéo quyền. Màn hình `/attend` và `/so-lien-lac`, smoke test điểm danh và nhật ký. |
| UC08.1 Báo cáo | Tổng hợp KPI theo lớp/kỳ, đối chiếu với dữ liệu nguồn và xuất báo cáo | Dùng hai lớp demo. Lấy thêm dữ liệu điểm danh, học phí và thể lực do các luồng kiểm thử tạo. Hiệp nghiệm thu báo cáo trong #16. |
