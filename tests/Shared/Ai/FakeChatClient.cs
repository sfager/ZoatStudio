using Microsoft.Extensions.AI;

namespace ZoatStudio.Tests.Shared;

/// <summary>Replays recorded replies and records every request it receives. No network, no model.</summary>
internal sealed class FakeChatClient : IChatClient
{
    private readonly Queue<object> _replies;

    public FakeChatClient(params object[] replies) => _replies = new Queue<object>(replies);

    /// <summary>Each request's messages, copied at the time of the call.</summary>
    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

    public List<ChatOptions?> Options { get; } = [];

    public static FakeChatClient FromFixtures(params string[] files) =>
        new(files.Select(f => (object)Fixtures.Read("ai", f)).ToArray());

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(messages.ToList());
        Options.Add(options);
        if (_replies.Count == 0)
        {
            throw new InvalidOperationException("The fake client has no more recorded replies.");
        }
        return _replies.Dequeue() switch
        {
            Exception ex => Task.FromException<ChatResponse>(ex),
            var text => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, (string)text))),
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
