using System.ComponentModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;

var mode = args.Length == 0 ? "all" : args[0];
if (args.Length > 1 || mode is not ("all" or "meai" or "maf"))
{
    Console.Error.WriteLine("Cách dùng: dotnet run --project seminar/UitStudentAssistant -- [meai|maf|all]");
    return 2;
}

var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
if (string.IsNullOrWhiteSpace(apiKey))
{
    Console.Error.WriteLine("Hãy cấu hình biến môi trường OPENAI_API_KEY.");
    return 2;
}

var model = Environment.GetEnvironmentVariable("OPENAI_MODEL");
if (string.IsNullOrWhiteSpace(model))
{
    model = "gpt-4o-mini";
}

using IChatClient client = new ChatClientBuilder(
        new OpenAIClient(apiKey).GetChatClient(model).AsIChatClient())
    .UseFunctionInvocation()
    .Build();

IList<AITool> tools =
[
    AIFunctionFactory.Create(StudentTools.GetSchedule),
    AIFunctionFactory.Create(StudentTools.GetDeadline)
];

const string instructions = """
    Bạn là trợ lý sinh viên UIT. Trả lời ngắn bằng tiếng Việt.
    Dùng công cụ để tra cứu lịch học và hạn nộp. Các dữ liệu này chỉ là ví dụ demo.
    Nếu thiếu dữ liệu, hãy nói rõ.
    """;

if (mode is "meai" or "all")
{
    Console.WriteLine("Demo 1 · Microsoft.Extensions.AI");
    ChatMessage[] messages =
    [
        new(ChatRole.System, instructions),
        new(ChatRole.User, "Thứ 4 tôi học gì và hạn nộp của SE310 là khi nào?")
    ];

    await foreach (var update in client.GetStreamingResponseAsync(
        messages, new ChatOptions { Tools = tools }))
    {
        Console.Write(update.Text);
    }

    Console.WriteLine();
}

if (mode is "maf" or "all")
{
    Console.WriteLine("Demo 2 · Microsoft Agent Framework");
    AIAgent agent = client.AsAIAgent(instructions: instructions, name: "TroLySinhVien", tools: tools);
    AgentSession session = await agent.CreateSessionAsync();

    Console.WriteLine(await agent.RunAsync("Thứ 4 tôi học gì?", session));
    Console.WriteLine(await agent.RunAsync("Môn đó có hạn nộp khi nào?", session));
}

return 0;

internal static class StudentTools
{
    [Description("Lấy lịch học mẫu theo số thứ trong tuần, từ 2 đến 7.")]
    public static string GetSchedule([Description("Số thứ, ví dụ 4 cho Thứ 4.")] int weekday)
    {
        Console.Error.WriteLine($"[Tool] GetSchedule({weekday})");
        return weekday == 4 ? "SE310, 7h30, phòng B1.2." : "Không có lịch mẫu cho ngày này.";
    }

    [Description("Lấy hạn nộp seminar và đồ án từ dữ liệu mẫu của môn học.")]
    public static string GetDeadline([Description("Mã môn học, ví dụ SE310.")] string courseCode)
    {
        Console.Error.WriteLine($"[Tool] GetDeadline({courseCode})");
        return string.Equals(courseCode, "SE310", StringComparison.OrdinalIgnoreCase)
            ? "Seminar tuần 10, đồ án tuần 15."
            : "Chưa có hạn nộp mẫu của môn này.";
    }
}
