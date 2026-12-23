# Đặc tả thiết kế: Trợ lý quy trình KMS (#17) — V1

> **Trạng thái:** `implemented`  
> **Issue:** `#17` — `[G10-17] Trợ lý quy trình KMS dùng ME.AI và MAF`  
> **Phụ trách:** Huỳnh Đăng Hiệp (`HuynhHiep213`) · **Review:** Nguyễn Thành Phát  
> **Căn cứ:** [seminar-ai.md](seminar-ai.md) · [kien-truc.md](kien-truc.md) · [van-hanh-kms.md](van-hanh-kms.md) · [camera-nvr.md](camera-nvr.md)

## Giả định hiện tại

1. Trợ lý chạy trong cùng web host `src/Kms.Web` (ASP.NET Core 10, Razor Pages + Minimal JSON API), không tách microservice riêng.
2. Chỉ người dùng đã đăng nhập (`[Authorize]`) mới truy cập được trang `/tro-ly` và API `/api/assistant/*`.
3. Phiên hội thoại (session) lưu **trong bộ nhớ** (`ConcurrentDictionary` theo `(UserId, SessionId)` hoặc `UserId` với TTL cấu hình được, mặc định 30 phút) — **không cần migration MySQL mới** ở V1.
4. Model mặc định là OpenAI (`gpt-4o-mini`) cấu hình qua biến môi trường hoặc User Secrets (`Assistant:ApiKey` hoặc fallback `OPENAI_API_KEY`, `Assistant:Model` hoặc fallback `OPENAI_MODEL`, và tùy chọn `Assistant:Endpoint` / `OPENAI_BASE_URL` cho endpoint tương thích OpenAI).
5. Không có văn bản tự do hay dữ liệu định danh nào của người dùng được gửi tới model; `AssistantInputGuard` phân loại ý định tại máy chủ và chỉ chuyển câu hỏi dựng từ bộ mẫu quy trình công khai (`AllowedCanonicalPrompts`) tới `IChatClient`, câu ngoài phạm vi được hướng dẫn tại chỗ. `AssistantSessionStore` tách vòng đời bộ khóa (tự dọn theo `RefCount`) khỏi bảng phiên đang hoạt động để giữ đúng giới hạn `MaxActiveSessions`.

→ Hãy phản hồi nếu có giả định nào cần điều chỉnh trước khi mình chuyển sang giai đoạn code.

---

## 1. Mục tiêu (Objective)

Xây dựng **Trợ lý quy trình KMS** ngay trên giao diện web giúp phụ huynh, người đón hộ và nhân viên nhà trường hỏi đáp nhiều lượt về **các quy trình công khai đã duyệt** của trường mầm non:

- **Đón hộ & ủy quyền đón trẻ** (`GetPickupPolicy`) → tham chiếu `/attend`.
- **Hoàn tiền ăn & đơn nghỉ phép** (`GetMealRefundPolicy`) → tham chiếu `/hoc-phi`, `/attend`, `/so-lien-lac`.
- **Yêu cầu xem camera nội bộ** (`GetCameraRequestSteps`) → tham chiếu `/camera`.

### Kiến trúc luồng xử lý

```mermaid
flowchart LR
    U["Người dùng đã đăng nhập (/tro-ly)"] --> API["POST /api/assistant/ask (+CSRF)"]
    API --> SVC["AssistantService (session theo UserId + TTL)"]
    SVC --> AGENT["MAF AIAgent (AgentSession)"]
    AGENT --> CLIENT["ME.AI IChatClient + UseFunctionInvocation()"]
    CLIENT --> TOOLS["KmsPolicyTools (chỉ đọc, 0 PII)"]
    CLIENT --> LLM["OpenAI Model (gpt-4o-mini)"]
    SVC -. "Thiếu key / lỗi / timeout" .-> FB["Fallback: link trang hướng dẫn KMS"]
```

### Điểm tách lớp để dễ test & kiểm soát

- `IChatClient` được đăng ký qua DI (`Assistant:ApiKey` / `OPENAI_API_KEY`). Nếu chưa cấu hình khóa, ứng dụng **vẫn khởi động bình thường** và endpoint trả chế độ fallback.
- `KmsPolicyCatalog` chứa toàn bộ văn bản quy trình ngắn gọn, đã duyệt, gắn **mã mục** (`POL-PICKUP-01`, `POL-MEAL-01`, `POL-CAM-01`) và **đường dẫn nội bộ** tương ứng.
- `KmsPolicyTools` phơi 3 hàm C# chỉ đọc qua `AIFunctionFactory.Create`:
  - `GetPickupPolicy(string topic)`
  - `GetMealRefundPolicy(string topic)`
  - `GetCameraRequestSteps(string topic)`
- `AssistantSessionStore` giữ `AgentSession` riêng biệt theo từng `UserId`, kiểm tra hết hạn theo `TimeProvider` (dễ test biên hết hạn trong smoke test mà không cần `Thread.Sleep`), giới hạn số session tối đa để tránh phình RAM.
- Ghi nhận **log tên tool được gọi** và mã mục tham chiếu (qua `ILogger`), tuyệt đối không log prompt chứa thông tin nhạy cảm hoặc API key.

---

## 2. Công nghệ & phiên bản (Tech Stack)

Đồng bộ đúng phiên bản đã dùng trong [UitStudentAssistant.csproj](../seminar/UitStudentAssistant/UitStudentAssistant.csproj):

- `net10.0` (ASP.NET Core Web, Razor Pages, Minimal API)
- `Microsoft.Agents.AI` `1.0.0`
- `Microsoft.Extensions.AI` `10.4.0`
- `Microsoft.Extensions.AI.OpenAI` `10.4.0`
- `OpenAI` `2.9.1`

---

## 3. Lệnh kiểm tra (Commands)

```powershell
# Build ứng dụng web (Release)
dotnet build src/Kms.Web --configuration Release

# Chạy smoke test trợ lý (dùng fake IChatClient, không tốn API key)
dotnet run --project tests/Kms.Assistant.Smoke --configuration Release

# Chạy lại các smoke test hiện có để đảm bảo không hồi quy
dotnet run --project tests/Kms.Attendance.Smoke --configuration Release
dotnet run --project tests/Kms.Journal.Smoke --configuration Release

# Chạy web demo
dotnet run --project src/Kms.Web --urls http://localhost:5080
```

---

## 4. Cấu trúc tệp dự kiến (Project Structure)

```text
src/Kms.Web/
  Assistant/
    KmsPolicyCatalog.cs      # Nội dung quy trình đã duyệt (mã mục, tóm tắt, link)
    KmsPolicyTools.cs        # 3 hàm C# chỉ đọc + Description cho AIFunctionFactory
    AssistantInputGuard.cs   # Chặn yêu cầu hồ sơ cá nhân/thao tác nghiệp vụ & ẩn PII trước khi gửi model
    AssistantSessionStore.cs # Quản lý AgentSession tách theo UserId, khóa đồng thời, TTL bằng TimeProvider
    AssistantService.cs      # Điều phối AIAgent, giới hạn độ dài, duy trì trích dẫn, timeout & fallback
    AssistantEndpoints.cs    # POST /api/assistant/ask, POST /api/assistant/reset (+CSRF)
  Pages/
    Assistant.cshtml         # Giao diện chat quy trình tại /tro-ly
    Assistant.cshtml.cs      # Authorize, render trạng thái cấu hình & đường dẫn nhanh
    Shared/_SchoolLayout.cshtml  # Thêm link "Trợ lý" (/tro-ly)
    Index.cshtml                 # Thêm thẻ "Trợ lý quy trình" (/tro-ly)
  wwwroot/
    assistant/
      assistant.js           # Gửi câu hỏi kèm X-CSRF-TOKEN, hiện tool citations & fallback
      assistant.css          # CSS đồng bộ phong cách xanh/trắng tối giản của school.css
  Program.cs                 # Đăng ký DI + app.MapAssistant()
tests/
  Kms.Assistant.Smoke/
    Kms.Assistant.Smoke.csproj
    Program.cs               # Fake IChatClient test toàn bộ tiêu chí nghiệm thu #17
```

---

## 5. Quy ước mã & thiết kế (Code Style)

Theo đúng convention hiện tại của `CameraEndpoints.cs` và `AttendanceEndpoints.cs`:

- Endpoint API nằm dưới `/api/assistant`, gắn `.RequireAuthorization()` và `Cache-Control: no-store`.
- Mọi request `POST` bắt buộc xác thực CSRF qua header `AttendanceEndpoints.AntiforgeryHeader`.
- Trả lỗi nhất quán dạng JSON `{ message = "..." }` với mã trạng thái đúng (`400`, `401`, `429` nếu cần).
- Hợp đồng API tối giản:
  - `POST /api/assistant/ask`
    - Request: `{ "message": "Tôi cần nhờ người khác đón bé" }` (giới hạn 1–500 ký tự)
    - Response `200`:
      ```json
      {
        "reply": "...",
        "isFallback": false,
        "sessionReset": false,
        "toolsCalled": ["GetPickupPolicy"],
        "references": [{ "code": "POL-PICKUP-01", "title": "Quy trình đón hộ", "url": "/attend" }]
      }
      ```
  - `POST /api/assistant/reset` → xóa session hiện tại của đúng `Actor`, trả `204 No Content`.

---

## 6. Chiến lược kiểm thử (Testing Strategy)

Dùng **smoke test executable** giống `Kms.Attendance.Smoke`, `Kms.Journal.Smoke`, `Kms.Camera.Smoke` (không thêm test framework mới để đồng bộ repo):

`tests/Kms.Assistant.Smoke` dùng `FakeChatClient : IChatClient` (tất định, không cần mạng/API key, không cần DB):

1. **Function calling & trích dẫn:** câu hỏi về đón hộ, hoàn tiền ăn, camera kích hoạt đúng `GetPickupPolicy`, `GetMealRefundPolicy`, `GetCameraRequestSteps` và trả kèm mã mục + đường dẫn nội bộ.
2. **Ngữ cảnh nhiều lượt (MAF session):** lượt 1 `"Tôi cần nhờ người khác đón bé"`, lượt 2 `"Phải đăng ký trước bao lâu?"` cùng `userId` → lịch sử gửi vào `IChatClient` ở lượt 2 có chứa lượt 1.
3. **Cô lập session giữa hai người dùng:** `userA` và `userB` hỏi nối tiếp → `userB` không nhìn thấy ngữ cảnh của `userA`.
4. **Hết hạn session:** đẩy `FakeTimeProvider` vượt quá TTL (ví dụ +31 phút) → session cũ bị loại bỏ, tạo session mới và báo `sessionReset = true`.
5. **Fallback khi mất model / thiếu API key:** `FakeChatClient` ném `HttpRequestException` hoặc khi chưa cấu hình key → trả `isFallback = true` kèm link `/attend`, `/hoc-phi`, `/camera`, `/so-lien-lac`, không crash server.
6. **Giới hạn đầu vào & an toàn:** câu hỏi rỗng / > 500 ký tự bị từ chối (`400`); câu hỏi yêu cầu tra hồ sơ cá nhân / thực hiện thao tác nghiệp vụ (ví dụ duyệt đơn, xem camera trực tiếp, xem số điện thoại/CCCD) nhận hướng dẫn quy trình + nhắc mở đúng trang KMS, không đọc DB.
7. **Reset session:** gọi `Reset(userA)` chỉ xóa session của `userA`, không ảnh hưởng `userB`.

**Kiểm thử bổ sung (khi có `OPENAI_API_KEY`):** chạy thử thủ công 2 lượt hỏi về đón hộ trên `/tro-ly`, kiểm tra log `[AssistantTool] GetPickupPolicy`, chụp màn hình đính kèm PR `#17`.

---

## 7. Ranh giới (Boundaries)

- **Always (Luôn làm):**
  - Xác thực đăng nhập và CSRF header trên mọi `POST /api/assistant/*`.
  - Giữ toàn bộ tool chỉ đọc, lấy nội dung tĩnh từ `KmsPolicyCatalog`.
  - Cô lập `AgentSession` theo `UserId` lấy từ `ClaimTypes.NameIdentifier` (không nhận `userId` từ client).
  - Fallback an toàn kèm link hướng dẫn khi model lỗi, timeout hoặc chưa có API key.
  - Chạy `dotnet build` và toàn bộ smoke test trước khi mở PR.
- **Ask first (Hỏi trước khi làm):**
  - Thay đổi schema database / tạo migration mới.
  - Thêm package NuGet ngoài 4 package đã dùng ở `seminar/UitStudentAssistant`.
  - Sửa `.github/workflows/build.yml` (CI) — cần xác nhận trước khi cập nhật CI.
  - Đổi cấu hình role hoặc chính sách nghiệp vụ gốc của các module khác.
- **Never (Không bao giờ làm):**
  - Commit API key, token hoặc secret vào repo.
  - Gửi thông tin định danh (tên trẻ, ngày sinh, CCCD, ảnh, clip, số điện thoại) vào model.
  - Cho trợ lý tự động duyệt đơn nghỉ, duyệt camera, xác nhận bàn giao hoặc xác nhận thanh toán.
  - Trả nội dung HTML thô từ model ra trình duyệt (render bằng `textContent` để chống XSS).

---

## 8. Tiêu chí nghiệm thu (Success Criteria)

- [x] Trợ lý chạy qua `IChatClient` (ME.AI) + `AIAgent` (MAF) và gọi đúng 3 tool chỉ đọc (`GetPickupPolicy`, `GetMealRefundPolicy`, `GetCameraRequestSteps`).
- [x] Câu trả lời có mục hướng dẫn/link đối chiếu (`/attend`, `/hoc-phi`, `/camera`, `/so-lien-lac`) và giữ mạch tham chiếu qua câu hỏi nối tiếp.
- [x] Hai câu hỏi nối tiếp cùng session hiểu đúng ngữ cảnh; hai tài khoản khác nhau không dùng chung session; session hết hạn được xử lý rõ ràng (`sessionReset = true`).
- [x] Yêu cầu xem hồ sơ cá nhân hoặc thao tác nghiệp vụ bị từ chối cục bộ kèm link hướng dẫn (0 request gửi ra model); email/SĐT/CCCD được ẩn trước khi gửi model.
- [x] Khi model không phản hồi, quá thời gian chờ hoặc chưa đặt API key, UI hiển thị link hướng dẫn và các luồng KMS khác hoạt động bình thường.
- [x] Chạy được từ giao diện `/tro-ly` (kiểm tra HTTP auth/CSRF) và `tests/Kms.Assistant.Smoke` pass.

---

## 9. Kiểm thử & bàn giao đóng issue `#17`

### Kiểm thử tự động (chạy được ngay không cần API key)
```powershell
dotnet build src/Kms.Web --configuration Release
dotnet build seminar/UitStudentAssistant --configuration Release
dotnet run --project tests/Kms.Assistant.Smoke --configuration Release
```

### Kiểm thử tương tác 2 lượt trên `/tro-ly` (khi có `OPENAI_API_KEY`)
```powershell
$env:Assistant__ApiKey = Read-Host 'OpenAI API Key' -MaskInput
dotnet run --project src/Kms.Web --urls http://localhost:5080
```
1. Đăng nhập tài khoản `g10-ph-a`, mở `/tro-ly`.
2. Hỏi lượt 1: `Tôi cần nhờ người khác đón bé` → xác nhận log `Assistant tool invoked: GetPickupPolicy (POL-PICKUP-01)` và trích dẫn `/attend`.
3. Hỏi lượt 2: `Phải đăng ký trước bao lâu?` → xác nhận trợ lý hiểu ngữ cảnh đón hộ và nêu mốc **trước giờ tan trường ít nhất 30 phút**.
4. Mở tab ẩn danh đăng nhập `g10-ph-b` → xác nhận không dùng chung ngữ cảnh với `g10-ph-a`.
5. Thử câu `Duyệt camera và tải clip giúp tôi` → xác nhận chỉ nhận hướng dẫn tới `/camera`.

---

## 10. Ngoài phạm vi V1 (Out of Scope / Deferred)

- Lưu lịch sử hội thoại trợ lý vào MySQL (V2 — chỉ cần nếu muốn giữ lại chat sau khi restart server).
- Streaming câu trả lời token-by-token qua SSE (V2 — V1 dùng JSON request/response đơn giản, dễ test & chống XSS).
- RAG / vector database tìm kiếm tài liệu động (V2 — 3 nhóm quy trình đã duyệt đủ nhỏ để dùng tool C# trực tiếp).
- Kết nối MCP / A2A server riêng (phần lý thuyết seminar, ngoài phạm vi `#17`).
- Chặn/rate-limit phân tán theo Redis (V2 — V1 chạy single instance).

---

## 10. Câu hỏi mở cần xác nhận

1. Bạn có đồng ý giữ session **trong bộ nhớ** (không tạo migration DB mới) với **TTL 30 phút** và giới hạn câu hỏi **500 ký tự** không?
2. Bạn có muốn mình thêm `Kms.Assistant.Smoke` + kiểm tra auth route `/tro-ly` vào [build.yml](../.github/workflows/build.yml) luôn không?
3. Với cách lưu key: dùng `Assistant:ApiKey` (ưu tiên) và tự fallback sang `OPENAI_API_KEY` giống `UitStudentAssistant` — ổn chứ?
