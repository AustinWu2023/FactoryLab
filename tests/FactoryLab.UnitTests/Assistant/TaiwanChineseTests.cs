using FactoryLab.Assistant;
using FactoryLab.Contracts.Api;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FactoryLab.UnitTests.Assistant;

public class TaiwanChineseTests
{
    [Fact]
    public void Finds_simplified_only_characters_once_in_order()
    {
        Assert.Equal(["轴", "转"], TaiwanChinese.FindSimplified("主轴转速：3465，转速正常"));
    }

    [Theory]
    [InlineData("CNC-001 目前的主軸轉速為 3465 rpm，資料時間 2026-12-13 19:30:14。")]
    [InlineData("之後、乾淨、裡面、峰值、著重、為了")] // Traditional forms, including Taiwan variants
    [InlineData("公里、干擾、表面、台灣、只有")] // characters that are also valid Traditional text
    [InlineData("No Chinese at all | 123")]
    public void Traditional_text_has_no_simplified_characters(string text) =>
        Assert.Empty(TaiwanChinese.FindSimplified(text));

    [Fact]
    public void Converts_to_taiwan_traditional_and_keeps_everything_else()
    {
        Assert.Equal("**主軸轉速 (spindleSpeed)**：3465；進給速率 1188.7；遙測數據；設備發送",
            TaiwanChinese.ToTraditional("**主轴转速 (spindleSpeed)**：3465；进给速率 1188.7；遥测数据；设备发送"));
        Assert.Equal("為", TaiwanChinese.ToTraditional("为")); // 爲 in OpenCC, 為 in Taiwan
        Assert.Equal("根據以後", TaiwanChinese.ToTraditional("根据以后")); // added on top of OpenCC
    }

    [Fact]
    public void Characters_outside_the_basic_plane_are_handled()
    {
        const string text = "𠀾 ok"; // a supplementary-plane character in the table
        Assert.Single(TaiwanChinese.FindSimplified(text));
        Assert.DoesNotContain("𠀾", TaiwanChinese.ToTraditional(text));
    }
}

public class AssistantTraditionalGuardTests
{
    [Fact]
    public async Task Traditional_reply_is_returned_as_is_with_one_model_call()
    {
        var chat = new ScriptedChatClient("目前共有 3 台設備。");

        var response = await CreateService(chat).AskAsync(Question(), CancellationToken.None);

        Assert.Equal("目前共有 3 台設備。", response.Reply);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task Simplified_reply_is_rewritten_once_without_tools()
    {
        var chat = new ScriptedChatClient("目前共有 3 台设备。", "目前共有 3 台設備。");

        var response = await CreateService(chat).AskAsync(Question(), CancellationToken.None);

        Assert.Equal("目前共有 3 台設備。", response.Reply);
        Assert.Equal(2, chat.Calls.Count);
        Assert.NotNull(chat.Calls[0].Options!.Tools);
        Assert.Null(chat.Calls[1].Options!.Tools);
        var last = chat.Calls[1].Messages[^1];
        Assert.Equal(ChatRole.User, last.Role);
        Assert.Contains("设", last.Text);
        Assert.Equal("目前共有 3 台设备。", chat.Calls[1].Messages[^2].Text);
    }

    [Fact]
    public async Task Simplified_characters_left_after_the_rewrite_are_converted()
    {
        var chat = new ScriptedChatClient("主轴转速为 3465。", "主轴转速为 3465。");

        var response = await CreateService(chat).AskAsync(Question(), CancellationToken.None);

        Assert.Equal("主軸轉速為 3465。", response.Reply);
        Assert.Equal(2, chat.Calls.Count);
    }

    [Fact]
    public async Task Empty_rewrite_falls_back_to_converting_the_first_reply()
    {
        var chat = new ScriptedChatClient("遥测数据正常。", "");

        var response = await CreateService(chat).AskAsync(Question(), CancellationToken.None);

        Assert.Equal("遙測數據正常。", response.Reply);
    }

    [Fact]
    public async Task Signature_covers_the_reply_that_is_returned()
    {
        var chat = new ScriptedChatClient("设备正常。", "设备正常。");
        var signer = new ConversationSigner(Options.Create(new AssistantOptions()), NullLogger<ConversationSigner>.Instance);

        var response = await CreateService(chat, signer).AskAsync(Question(), CancellationToken.None);

        Assert.Equal("設備正常。", response.Reply);
        Assert.True(signer.Verify([.. Question().Messages, new AssistantChatMessage("assistant", response.Reply, response.Signature),
            new AssistantChatMessage("user", "謝謝")]));
    }

    private static AssistantChatRequest Question() => new() { Messages = [new AssistantChatMessage("user", "目前有幾台設備？")] };

    private static AssistantChatService CreateService(IChatClient chat, ConversationSigner? signer = null) =>
        new(chat, DeviceToolsTests.CreateTools(),
            signer ?? new ConversationSigner(Options.Create(new AssistantOptions()), NullLogger<ConversationSigner>.Instance),
            Options.Create(new AssistantOptions()), Options.Create(new OllamaOptions()),
            new FakeTimeProvider(), NullLogger<AssistantChatService>.Instance);

    /// <summary>Returns the scripted replies in order and records what it was asked.</summary>
    private sealed class ScriptedChatClient(params string[] replies) : IChatClient
    {
        private readonly Queue<string> _replies = new(replies);

        public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(([.. messages], options));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _replies.Dequeue())));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
