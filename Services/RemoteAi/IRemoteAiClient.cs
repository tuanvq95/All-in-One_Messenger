using System.Threading;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Services.RemoteAi;

public interface IRemoteAiClient
{
    Task<ViewResult> ViewAsync(string sessionId, long since, CancellationToken ct);
    Task<SubmitResult> SubmitAsync(SubmitRequest request, CancellationToken ct);
}
