# Thiết kế luồng camera nội bộ và adapter NVR

Phần thiết kế của Hà Khải Vinh cho **Issue #4** (tiền đề triển khai **Issue #8 · UC05.1 · KMS-03**, review bởi Nguyễn Phúc Thịnh). Tài liệu chốt trạng thái đơn, trạng thái tác vụ trích xuất, ma trận phân quyền, hợp đồng `INvrAdapter`, cơ chế ghi nhật ký `audit_events` và chính sách thử lại khi lỗi trên schema hiện có tại [Camera.cs](../src/Kms.Web/Data/Camera.cs) và [KmsDbContext.cs](../src/Kms.Web/Data/KmsDbContext.cs).

## 1. Nguyên tắc an toàn và phạm vi nghiệp vụ

- **Tuyệt đối không phát trực tuyến ra Internet.** Camera lớp học ghi hình cục bộ vào đầu ghi NVR trên mạng LAN trường. Web KMS không mở cổng stream công khai và không cấp liên kết tải tệp clip về thiết bị cá nhân của phụ huynh.
- **Khung giờ yêu cầu tối đa 60 phút/đơn.** Ràng buộc được kiểm tra cả ở lớp nghiệp vụ và ở MySQL qua `ck_camera_request_interval` (`IncidentEndsAtUtc > IncidentStartsAtUtc` và chênh lệch `<= 60` phút). Không chấp nhận mốc kết thúc nằm ở tương lai.
- **Thời hạn lưu trữ NVR.** BA nêu 30–60 ngày ở quy định chung và 30 ngày ở UC05.1. Mỗi thiết bị `camera_devices` mang cột `RetentionDays` (mặc định `30` ngày cho demo, cho phép cấu hình `30..60`). Nếu `IncidentStartsAtUtc < RequestedAtUtc - RetentionDays` (theo ngày nghiệp vụ Việt Nam hoặc UTC nhất quán với cấu hình đầu ghi), hệ thống từ chối ngay ở bước tạo đơn (ngoại lệ 3a) và hướng dẫn liên hệ trực tiếp BGH.
- **Định danh đơn yêu cầu.** Sinh mã duy nhất theo định dạng `CAM-REQ-[MãLớp]-[YYYYMMDD]-[MãSố]`, với `YYYYMMDD` tính theo múi giờ `Asia/Ho_Chi_Minh` của ngày tạo đơn và `MãSố` tăng dần 3 chữ số (`001`, `002`, ...) trong ngày/lớp bên trong giao dịch khóa dòng lớp (`SELECT ... FROM classrooms WHERE Id = @id FOR UPDATE`) để chống trùng khóa duy nhất `camera_requests.Code`.
- **Lưu trữ tệp ngoài web root.** Ảnh bằng chứng (`camera_evidence`), clip nội bộ đã chèn watermark (`camera_export_jobs.OutputFileId`) và biên bản có chữ ký (`incident_minutes.SignedDocumentFileId`) được lưu ngoài `wwwroot`, chỉ đăng ký siêu dữ liệu (`StorageKey`, `ContentType`, `Sha256`, `SizeBytes`) vào `stored_files`:
  - `App_Data/camera-evidence` — ảnh JPEG/PNG tối đa 5 MB/ảnh, tối đa 5 ảnh/đơn (kiểm tra magic bytes thực tế).
  - `App_Data/camera-exports` — tệp MP4 nội bộ đã chèn watermark và tính SHA-256.
  - `App_Data/camera-minutes` — tệp PDF hoặc ảnh JPEG/PNG biên bản ký, tối đa 10 MB.
- **Giữ nguyên schema hiện tại.** Không cần tạo migration mới cho luồng cơ bản ở #8 vì 6 bảng `camera_devices`, `camera_requests`, `camera_evidence`, `camera_export_jobs`, `viewing_appointments`, `incident_minutes` đã đáp ứng đủ ràng buộc.

## 2. Máy trạng thái: Xét duyệt độc lập với Tác vụ trích xuất

### 2.1. Trạng thái đơn yêu cầu (`CameraRequest.Status` + `IncidentMinutes`)

Trong [Camera.cs](../src/Kms.Web/Data/Camera.cs), `CameraReviewStatus` gồm `PendingReview`, `Approved`, `Rejected`. Sơ đồ hoạt động BA có nhãn `RESOLVED` khi đóng sự cố; để tránh thay đổi schema không cần thiết và giữ rạch ròi giữa **quyết định duyệt của BGH** với **kết thúc xử lý sự cố**, trạng thái hiển thị của đơn được xác định như sau:

```mermaid
stateDiagram-v2
    [*] --> PendingReview: Phụ huynh/GV gửi đơn hợp lệ
    PendingReview --> Rejected: BGH từ chối (bắt buộc ReviewNotes)
    PendingReview --> Approved: BGH phê duyệt (+ tạo CameraExportJob)
    Approved --> Closed: Ghi IncidentMinutes (BA: RESOLVED)
    Rejected --> [*]
    Closed --> [*]
```

| Trạng thái lưu DB | Điều kiện suy ra trạng thái nghiệp vụ | Ý nghĩa & thao tác cho phép |
|---|---|---|
| `PendingReview` | Chưa có quyết định duyệt | Chờ BGH thẩm định. Không cho tạo job trích xuất, lịch hẹn hay biên bản. |
| `Rejected` | BGH từ chối, bắt buộc có `ReviewNotes` | Trạng thái kết thúc. Phụ huynh thấy lý do từ chối. Không thể duyệt lại; nếu cần phải tạo đơn mới. |
| `Approved` (chưa có `IncidentMinutes`) | Đã duyệt, đang xử lý | Tự động sinh đúng 1 `CameraExportJob` (cùng transaction với quyết định duyệt). Cho phép theo dõi/retry job, tạo/hủy `ViewingAppointment`, xem clip tại phòng giám sát trường, và lập `IncidentMinutes`. |
| `Approved` (đã có `IncidentMinutes`) | **Đã đóng (`RESOLVED`)** | Hồ sơ sự cố đã kết thúc, khóa chỉnh sửa biên bản và không cho tạo thêm lịch hẹn mới. |

### 2.2. Trạng thái tác vụ trích xuất (`CameraExportJob.Status`)

Do `camera_export_jobs.CameraRequestId` có khóa duy nhất (`IsUnique`), mỗi đơn đã duyệt có **tối đa một bản ghi job**. Mọi lần chạy lại đều cập nhật trên chính bản ghi đó, tăng `AttemptCount` và ghi dấu vết kiểm toán.

```mermaid
stateDiagram-v2
    [*] --> Queued: BGH duyệt đơn (AttemptCount = 0)
    Queued --> Running: Worker nhận job (AttemptCount++, LastAttemptAtUtc = now)
    Running --> Succeeded: Adapter xuất clip + watermark + SHA-256 + lưu StoredFile
    Running --> Failed: Lỗi NVR / FFmpeg / I/O (lưu FailureMessage)
    Failed --> Queued: Thử lại tự động (<= MaxAutoRetries) hoặc Kỹ thuật/BGH bấm Retry
    Succeeded --> [*]
```

- Khi ở trạng thái `Running`, worker phải lấy khóa lạc quan / cập nhật có điều kiện (`WHERE Id = @id AND Status = 'Queued'`) để bảo đảm hai worker không xử lý cùng một job.
- Nếu worker bị dừng đột ngột khi job kẹt ở `Running` quá ngưỡng cấu hình (`Camera:StaleJobMinutes`, mặc định `15` phút), chu kỳ quét tiếp theo chuyển job về `Failed` với thông điệp quá thời gian chờ để áp dụng quy tắc thử lại.

## 3. Ma trận phân quyền theo vai trò và phạm vi dữ liệu

Đồng bộ với cách cấu hình role của module điểm danh (`Attendance:ManagementRole`, mặc định `SchoolManagement`), module camera đọc tên vai trò qua cấu hình để khớp ngay với phần seed role của #1/#2:

- `Camera:ManagementRole` (mặc định `SchoolManagement`) — Ban Giám Hiệu.
- `Camera:TechnicianRole` (mặc định `CameraTechnician`) — Cán bộ Kỹ thuật Camera.
- Vai trò **Giáo viên chủ nhiệm / Bảo mẫu** được xác thực trực tiếp theo `class_assignments` còn hiệu lực vào ngày sự cố hoặc ngày hiện tại.
- Vai trò **Phụ huynh** được xác thực trực tiếp theo `guardian_students` gắn với `StudentId`.

| Hành động / API | Phụ huynh | Giáo viên lớp | Ban Giám Hiệu | Kỹ thuật Camera | Kiểm tra phạm vi ở server |
|---|---|---|---|---|---|
| Quản lý danh mục `camera_devices` (xem, thêm, cập nhật trạng thái/hạn lưu) | Không | Chỉ xem camera lớp mình | Có | Có | Không lộ thông tin kết nối nội bộ NVR cho phụ huynh. |
| Tạo đơn yêu cầu trích xuất + tải ảnh bằng chứng | Có (con mình) | Có (trẻ lớp mình) | Không (hoặc qua vai trò giám hộ) | Không | Kiểm tra `StudentPlacement` của trẻ thuộc đúng `ClassroomId` của `CameraDevice` tại ngày sự cố. |
| Xem danh sách & chi tiết đơn (trạng thái, lý do từ chối, lịch hẹn) | Chỉ đơn của con mình | Chỉ đơn thuộc lớp mình phụ trách | Toàn trường | Toàn trường (chỉ phục vụ vận hành job) | Chặn truy cập chéo trẻ/lớp trả HTTP `403`. |
| Xem ảnh bằng chứng (`camera_evidence`) | Đơn của con mình | Đơn lớp mình | Toàn trường | Không cần | Trả file qua endpoint có kiểm quyền + `X-Content-Type-Options: nosniff`. |
| Phê duyệt / Từ chối đơn | Không | Không | **Chỉ BGH** | Không | BGH là cổng thẩm định duy nhất (Gatekeeper theo BA). |
| Kích hoạt trích xuất / Xem lỗi job / Bấm thử lại (`Retry`) | Không | Không | Có | Có | Chỉ cho retry khi `CameraRequest.Status == Approved` và `Job.Status == Failed`. |
| Phát/xem clip nội bộ đã watermark (tại phòng giám sát trường) | **Không** | **Không** | **Có** (tại phiên đăng nhập BGH ở trường) | Có (kiểm tra kỹ thuật sau xuất) | Không trả link công khai, `Cache-Control: no-store`, `Content-Disposition: inline`, ghi `AuditEvent` mỗi lần mở xem. |
| Tạo / Hủy lịch hẹn xem tại trường (`viewing_appointments`) | Chỉ xem lịch hẹn của mình | Chỉ xem lịch hẹn lớp mình | **Chỉ BGH** | Không | Chỉ tạo khi đơn `Approved` và chưa đóng `IncidentMinutes`. |
| Lập biên bản & đóng sự cố (`incident_minutes`) | Không (chỉ xem trạng thái đã đóng) | Không | **Chỉ BGH** | Không | Yêu cầu job đã `Succeeded` (hoặc ghi rõ lý do nếu đóng ngoại lệ), 1 biên bản duy nhất/đơn. |
| Xem nhật ký `audit_events` của phân hệ camera | Không | Không | Có | Có (phạm vi thiết bị/job) | Chỉ đọc, không cho sửa/xóa. |

## 4. Hợp đồng Adapter NVR và Watermark (`INvrAdapter`)

Tách biệt hoàn toàn nghiệp vụ web KMS khỏi giao thức phần cứng đầu ghi thông qua interface `INvrAdapter` đặt trong `src/Kms.Web/Camera/`:

```csharp
public sealed record NvrClipRequest(
    long JobId,
    string RequestCode,
    string RecorderKey,
    string ChannelKey,
    DateTime IncidentStartsAtUtc,
    DateTime IncidentEndsAtUtc,
    string StudentCode,
    string ClassroomCode,
    string SchoolName,
    DateTime ExportedAtUtc,
    string OutputDirectory);

public sealed record NvrClipResult(
    string FilePath,
    string ContentType,
    long SizeBytes,
    string Sha256,
    bool IsSimulated);

public sealed class NvrAdapterException(string message, bool isTransient, Exception? inner = null)
    : Exception(message, inner)
{
    public bool IsTransient { get; } = isTransient;
}

public interface INvrAdapter
{
    Task<NvrClipResult> ExportWatermarkedClipAsync(NvrClipRequest request, CancellationToken ct);
}
```

### 4.1. Hai chiến lược triển khai

1. **`SimulatedNvrAdapter` (mặc định cho môi trường dev/demo/CI):**
   - Dùng cho giai đoạn chưa có đầu ghi vật lý trên LAN.
   - Đánh dấu rõ `IsSimulated = true` và nhúng nhãn **`DEMO / MÔ PHỎNG NVR`** trong khung hình video.
   - Chạy FFmpeg (khi có trên máy) để sinh clip MP4 ngắn tổng hợp (`lavfi` `testsrc2` + lớp chữ `drawtext`) mang đầy đủ **Watermark định danh** theo BA:
     - Tên trường (cấu hình `Camera:SchoolName`, mặc định `Truong Mam Non KMS G10`)
     - Mã yêu cầu (`CAM-REQ-...`)
     - Mã học sinh (`Student.Code`) & Mã lớp (`Classroom.Code`)
     - Khung giờ sự cố (giờ Việt Nam) & thời điểm trích xuất
   - Cho phép cấu hình kênh giả lập lỗi có chủ đích (ví dụ `ChannelKey` kết thúc bằng `-FAIL-ONCE` hoặc cờ tiêm lỗi trong smoke test) để kiểm thử đầy đủ luồng `Failed -> Retry -> Succeeded` mà không phụ thuộc phần cứng.
   - Trong trường hợp môi trường không có FFmpeg ở chế độ test đơn vị, adapter chỉ cho phép fallback giả lập khi bật rõ cấu hình test (`Camera:AllowSyntheticFallback = true`); môi trường dev/demo yêu cầu FFmpeg thật để tạo clip MP4 có watermark xem được trên trình duyệt.

2. **Mở rộng cho đầu ghi NVR thật trên LAN (khi có model cụ thể):**
   - Đăng ký qua cấu hình `Camera:AdapterMode` (`Simulated` | `LanNvr`).
   - Kết nối trực tiếp API/SDK của đầu ghi (ví dụ Hikvision ISAPI, Dahua CGI/RPC hoặc RTSP playback nội bộ) bằng `RecorderKey` và `ChannelKey`, tải đoạn video gốc vào thư mục tạm ngoài web root, chạy FFmpeg chèn cùng bộ watermark, tính SHA-256, di chuyển nguyên tử (atomic move) sang `App_Data/camera-exports` và xóa tệp tạm ngay sau khi hoàn tất.
   - Thông tin xác thực NVR (username/password/IP nội bộ) nằm trong cấu hình bí mật (User Secrets / biến môi trường), **không lưu vào bảng `camera_devices`**.

## 5. Chính sách hàng đợi và thử lại khi lỗi

- **Thực thi nền:** Một `BackgroundService` (`CameraExportWorker`) trong `Kms.Web` (có thể tách thành process worker riêng trên LAN mà không đổi DB contract) định kỳ nhận các `CameraExportJob` ở trạng thái `Queued`, sắp xếp theo `EnqueuedAtUtc`.
- **Phân loại lỗi:**
  - **Lỗi tạm thời (`NvrAdapterException.IsTransient == true`):** mất kết nối LAN tạm thời, timeout đầu ghi, FFmpeg bận → tự động thử lại theo backoff tăng dần (`30 giây`, `2 phút`, `5 phút`), tối đa `Camera:MaxAutoRetries` (mặc định `3` lần). Trong lúc chờ retry tự động, lưu `FailureMessage` của lần gần nhất; vượt quá `MaxAutoRetries` chuyển sang `Failed` để Kỹ thuật Camera hoặc BGH xử lý.
  - **Lỗi vĩnh viễn (`IsTransient == false`):** sai `RecorderKey`/`ChannelKey`, thiết bị bị vô hiệu hóa, không có dữ liệu ghi hình trên NVR → chuyển thẳng sang `Failed` (không lặp vô ích), ghi rõ `FailureMessage` (cắt tối đa 500 ký tự, không ghi mật khẩu hay stack trace nhạy cảm).
- **Thử lại thủ công (`POST /api/camera/requests/{id}/export/retry`):**
  - Chỉ Kỹ thuật Camera hoặc BGH được kích hoạt khi `CameraRequest.Status == Approved`, chưa có `IncidentMinutes`, và `CameraExportJob.Status == Failed`.
  - Cập nhật `Status = Queued`, xóa `FailureMessage` cũ, giữ nguyên `AttemptCount` tích lũy để theo dõi tổng số lần thử, và ghi `AuditEvent`.
- **Dọn tệp an toàn:** Nếu lỗi xảy ra sau khi ghi tệp ra đĩa nhưng trước khi `Commit` DB, xóa ngay tệp mồ côi khỏi `App_Data/camera-exports` (tương tự mẫu dọn ảnh trong [Pickup.cs](../src/Kms.Web/Attendance/Pickup.cs)).

## 6. Nhật ký kiểm toán (`audit_events`) và Thông báo (`notifications`)

### 6.1. Bắt buộc ghi `AuditEvent` cho mọi thao tác nhạy cảm

Mỗi bản ghi lưu trong cùng transaction với thao tác nghiệp vụ (hoặc ngay sau lần đọc tệp thành công/bị từ chối):

| `Action` | `ResourceType` | `ResourceKey` | `Outcome` tiêu biểu |
|---|---|---|---|
| `camera.device.upsert` | `CameraDevice` | `Device.Id` | `Succeeded` |
| `camera.request.submit` | `CameraRequest` | `Request.Code` | `Succeeded`, `RejectedExpired`, `RejectedDuration` |
| `camera.request.approve` | `CameraRequest` | `Request.Code` | `Succeeded` |
| `camera.request.reject` | `CameraRequest` | `Request.Code` | `Succeeded` |
| `camera.export.attempt` | `CameraExportJob` | `Request.Code` | `Succeeded`, `FailedTransient`, `FailedPermanent` |
| `camera.export.retry` | `CameraExportJob` | `Request.Code` | `Queued` |
| `camera.clip.view` | `CameraExportJob` | `Request.Code` | `Succeeded`, `Denied` |
| `camera.appointment.schedule` | `ViewingAppointment` | `Appointment.Id` | `Succeeded` |
| `camera.appointment.cancel` | `ViewingAppointment` | `Appointment.Id` | `Succeeded` |
| `camera.minutes.close` | `IncidentMinutes` | `Request.Code` | `Succeeded` |

### 6.2. Đồng bộ `Notification` (chống gửi trùng bằng `EventKey`)

Theo đúng ràng buộc duy nhất `(RecipientId, EventKey)` của bảng `notifications` và mẫu tích hợp với module liên lạc (#10):

- **Tạo đơn mới:** gửi tới tất cả tài khoản thuộc role BGH (`EventKey = camera-request:{id}:submitted`, `RelativeUrl = /camera?request={id}`).
- **BGH duyệt đơn:** gửi tới người tạo đơn và các phụ huynh của trẻ (`EventKey = camera-request:{id}:approved`).
- **BGH từ chối đơn:** gửi kèm lý do tới người tạo đơn và phụ huynh của trẻ (`EventKey = camera-request:{id}:rejected`).
- **Trích xuất thành công / thất bại cuối:** gửi tới BGH và Kỹ thuật Camera (`EventKey = camera-export:{jobId}:attempt-{n}:{status}`).
- **Tạo hoặc hủy lịch hẹn:** gửi giấy mời/cập nhật lịch hẹn tới phụ huynh và giáo viên chủ nhiệm lớp (`EventKey = camera-appointment:{appointmentId}:scheduled` hoặc `:cancelled`).
- **Đóng biên bản:** gửi xác nhận kết thúc hồ sơ sự cố tới phụ huynh (`EventKey = camera-minutes:{requestId}:closed`).

## 7. Hợp đồng API và Giao diện dự kiến cho Issue #8

Bám sát mẫu của [AttendanceEndpoints.cs](../src/Kms.Web/Attendance/AttendanceEndpoints.cs) và sơ đồ tuần tự BA (mục 2.3.3):

- **Trang giao diện responsive:** `/camera` (Desktop Web cho BGH / Kỹ thuật / Giáo viên, Mobile Web cho Phụ huynh).
- **Chống CSRF:** `Program.cs` hiện đăng ký header toàn cục `X-Kms-Attendance` cho `IAntiforgery`. Khi triển khai #8, thống nhất chuyển tên header sang tên dùng chung (ví dụ `X-Kms-Csrf` ở cả hai module nếu nhóm đồng ý) hoặc tái sử dụng đúng cấu hình `AntiforgeryOptions` hiện có để không làm gãy kiểm thử của module điểm danh.
- **Nhóm API `/api/camera` (yêu cầu đăng nhập, `Cache-Control: no-store`):**
  - `GET /api/camera/workspace` — trả vai trò hiện hành, danh sách lớp/trẻ/camera trong phạm vi và danh sách đơn được phép xem.
  - `GET /api/camera/devices`, `POST /api/camera/devices`, `PUT /api/camera/devices/{id}` — quản lý thiết bị camera (BGH / Kỹ thuật).
  - `POST /api/camera/requests` — gửi đơn yêu cầu kèm `multipart/form-data` ảnh bằng chứng (Phụ huynh / Giáo viên).
  - `GET /api/camera/requests/{id}` — xem chi tiết đơn, trạng thái job, danh sách lịch hẹn và biên bản (theo phạm vi quyền).
  - `GET /api/camera/requests/{id}/evidence/{fileId}` — xem ảnh bằng chứng (theo phạm vi quyền).
  - `PUT /api/camera/requests/{id}/approve` — BGH phê duyệt, tự động tạo `CameraExportJob` (có thể kèm lịch hẹn ban đầu nếu muốn).
  - `PUT /api/camera/requests/{id}/reject` — BGH từ chối kèm `reviewNotes` bắt buộc.
  - `POST /api/camera/requests/{id}/export/retry` — Kỹ thuật / BGH yêu cầu chạy lại job bị `Failed`.
  - `GET /api/camera/requests/{id}/clip` — phát clip nội bộ đã watermark (chỉ BGH / Kỹ thuật, hỗ trợ range streaming, `inline`, ghi `AuditEvent`).
  - `POST /api/camera/requests/{id}/appointments` và `POST /api/camera/appointments/{appointmentId}/cancel` — BGH tạo/hủy lịch hẹn xem tại trường.
  - `POST /api/camera/requests/{id}/minutes` và `GET /api/camera/requests/{id}/minutes/document` — BGH ghi biên bản đóng sự cố và xem tài liệu đã ký.

## 8. Tiêu chí kiểm thử hồi quy cho Issue #8

Bổ sung project smoke test (ví dụ `tests/Kms.Camera.Smoke`) chạy trên MySQL 8.4 trong CI [build.yml](../.github/workflows/build.yml), kiểm chứng các tình huống bắt buộc:

1. **Giới hạn 60 phút:** gửi đơn 61 phút hoặc mốc kết thúc `<=` mốc bắt đầu bị từ chối HTTP `400`.
2. **Hạn lưu NVR (30 ngày):** gửi đơn có mốc sự cố cũ hơn `RetentionDays` bị từ chối kèm thông báo hết hạn lưu trữ (ngoại lệ 3a).
3. **Phân quyền chéo:** phụ huynh khác hoặc giáo viên lớp khác gửi/xem đơn hoặc ảnh bằng chứng bị chặn `403`; phụ huynh gọi endpoint duyệt hoặc xem clip bị chặn `403`.
4. **Duyệt & từ chối:** từ chối thiếu lý do bị chặn `400`; duyệt thành công sinh đúng 1 `CameraExportJob` ở trạng thái `Queued` và gửi `Notification`; không thể duyệt/từ chối đơn đã xử lý (`409`).
5. **Trích xuất lỗi & thử lại:** mô phỏng lần xuất đầu thất bại (`Failed`, có `FailureMessage`, `AttemptCount == 1`), bấm retry đưa lại `Queued`, lần 2 thành công (`Succeeded`, `AttemptCount == 2`, có `OutputFileId` và `Sha256` khớp tệp trên đĩa).
6. **Lịch hẹn, biên bản & kiểm toán:** BGH tạo lịch hẹn, hủy lịch cũ, tạo lịch mới, xem clip (ghi nhận `camera.clip.view`), lập `IncidentMinutes` đóng sự cố (chặn tạo thêm biên bản thứ hai), và xác nhận đầy đủ dòng `audit_events` tương ứng.

## 9. Điểm cần chốt khi review Issue #4

- Xác nhận tên Role chính thức của **Ban Giám Hiệu** (`SchoolManagement`) và **Cán bộ Kỹ thuật Camera** (`CameraTechnician`) với #1/#2.
- Xác nhận giữ `CameraReviewStatus` gồm 3 giá trị và biểu diễn trạng thái đóng (`RESOLVED` trong BA) bằng sự tồn tại của bản ghi `incident_minutes` để không cần thêm migration.
- Xác nhận header antiforgery dùng chung giữa các module web để không xung đột với [AttendanceEndpoints.cs](../src/Kms.Web/Attendance/AttendanceEndpoints.cs).
