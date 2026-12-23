using System.Threading.Channels;

namespace Services.Core;

public interface IServiceEvents
{
    Task<ServiceResult> FollowAsync(ChannelWriter<string> output, CancellationToken ct);
    Task<IReadOnlyList<string>> OlderAsync(string cursor, CancellationToken ct);
}
