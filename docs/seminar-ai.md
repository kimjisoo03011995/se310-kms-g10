# Microsoft.Extensions.AI và Microsoft Agent Framework

## Hai tầng dùng chung model và công cụ

**Microsoft.Extensions.AI (ME.AI)** chuẩn hóa cách ứng dụng .NET giao tiếp với model qua `IChatClient`. Adapter `AsIChatClient()` bọc SDK của provider. `GetResponseAsync` trả kết quả hoàn chỉnh, `GetStreamingResponseAsync` trả từng phần. `ChatClientBuilder.UseFunctionInvocation()` xử lý vòng lặp model yêu cầu gọi tool, ứng dụng chạy hàm C# rồi đưa kết quả trở lại model. `AIFunctionFactory.Create` mô tả hàm cho model, `ChatOptions.Tools` cung cấp công cụ cho yêu cầu. Với ME.AI trực tiếp, ứng dụng giữ danh sách `ChatMessage` khi cần hội thoại nhiều lượt. Có thể dùng DI và telemetry để quản lý provider và theo dõi lượt gọi. [Microsoft Learn về IChatClient](https://learn.microsoft.com/en-us/dotnet/ai/ichatclient)

**Microsoft Agent Framework (MAF)** sử dụng `IChatClient` để tạo `AIAgent` có vai trò, instructions và danh sách tool. `CreateSessionAsync` tạo session, các lần `RunAsync` dùng cùng session có thể nối ngữ cảnh. Workflow ghép nhiều bước hoặc agent. MCP kết nối agent với công cụ hoặc dữ liệu qua một giao thức chung. A2A cho phép các agent trao đổi qua mạng. Ba khái niệm này thuộc phần lý thuyết seminar. [Microsoft Agent Framework 1.0](https://devblogs.microsoft.com/agent-framework/microsoft-agent-framework-version-1-0/) · [API AsAIAgent](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.chatclientextensions.asaiagent?view=agent-framework-dotnet-latest)

## Demo Trợ lý sinh viên UIT

Mã demo ở [seminar/UitStudentAssistant](../seminar/UitStudentAssistant/Program.cs). Dùng dữ liệu giả lập và các gói đã ghi phiên bản trong project. Cấu hình `OPENAI_API_KEY` trong môi trường chạy bằng cơ chế quản lý bí mật của nhóm. `OPENAI_MODEL` là tùy chọn, mặc định `gpt-4o-mini`. Tài khoản cần có quyền gọi model có hỗ trợ tool.

```powershell
dotnet run --project seminar/UitStudentAssistant -- meai
dotnet run --project seminar/UitStudentAssistant -- maf
dotnet run --project seminar/UitStudentAssistant -- all
```

- **ME.AI, phút 15–22.** Chạy `meai`. Hỏi một câu cần cả lịch và deadline. Chỉ ra dòng log `[Tool]` từ hai hàm và phần text trả về khi stream.
- **MAF, phút 22–29.** Chạy `maf`. Lượt một hỏi lịch thứ Tư, lượt hai hỏi “Môn đó có hạn nộp khi nào?”. Quan sát hai lượt dùng chung session để tham chiếu môn SE310. Chạy `all` để minh họa đúng cùng một đối tượng client và bộ tool được dùng qua cả hai demo.
- **Tổng duyệt.** Chạy trên máy trình chiếu và quay video dự phòng. Phần quiz bám đúng hai phần lý thuyết. Kết thúc bằng slide cảm ơn và mời hỏi đáp trong PPTX nhóm đã có.

## Trợ lý quy trình trong KMS

Luồng đề xuất là `Phụ huynh → endpoint chat KMS → AIAgent → IChatClient → model`. Đăng ký tool chỉ đọc như `GetPickupPolicy`, `GetMealRefundPolicy` và `GetCameraRequestSteps`, lấy từ nội dung quy trình đã duyệt. Tool trả nội dung ngắn và mã mục hoặc link trang hướng dẫn để người dùng đối chiếu. Ví dụ hai lượt “Tôi cần nhờ người khác đón bé” và “Phải đăng ký trước bao lâu?” minh họa session của MAF, còn log lời gọi `GetPickupPolicy` thể hiện function calling của ME.AI.

Khi tích hợp web, gắn session với tài khoản, đặt thời hạn và giới hạn độ dài câu hỏi. Cấp nguồn riêng gồm bài hướng dẫn đã duyệt, loại bỏ dữ liệu nhận diện khỏi đầu vào gửi model. Giao diện nhắc người dùng hỏi về quy trình và giữ biểu mẫu nghiệp vụ riêng. BGH xét duyệt camera, giáo viên xác nhận bàn giao, kế toán đối soát thanh toán qua luồng KMS và quyền tương ứng. Khi model không phản hồi, hiện đường dẫn đến trang hướng dẫn. Kiểm thử khả năng trả lời đúng chính sách, nhớ câu trước, kết thúc session và từ chối yêu cầu hồ sơ cá nhân.
