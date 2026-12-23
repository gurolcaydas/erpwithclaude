using Erp.Api.Data;

namespace Erp.Api;

/// <param name="Status">Sent, Accepted, Rejected or Failed.</param>
public sealed record GatewayAnswer(EDocumentStatus Status, string Note);

/// <summary>
/// The connection to an e-Fatura integrator (özel entegratör). To connect one, implement this for its API, register it in
/// <see cref="EDocumentGateways"/> under a name and set EDocuments:Provider to that name. Nothing else has to change.
/// The integrator puts the company's financial seal on the XML and passes it to Gelir İdaresi Başkanlığı.
/// </summary>
public interface IEDocumentGateway
{
    bool Connected { get; }

    /// <summary>
    /// Sends the document. It can be called again for the same document when an earlier answer was lost, so the
    /// implementation has to use the document's Uuid (ETTN) to avoid sending it twice.
    /// </summary>
    /// <param name="receiverAlias">The buyer's electronic mailbox; empty lets the integrator choose.</param>
    Task<GatewayAnswer> Send(EDocument document, string receiverAlias, CancellationToken cancel);

    /// <summary>What became of a document sent earlier.</summary>
    Task<GatewayAnswer> Status(EDocument document, CancellationToken cancel);
}

/// <summary>Used until an integrator is chosen. Documents are written and numbered, and stay here.</summary>
public sealed class NoGateway : IEDocumentGateway
{
    public bool Connected => false;
    public Task<GatewayAnswer> Send(EDocument document, string receiverAlias, CancellationToken cancel) => throw new RuleException("edoc_not_connected");
    public Task<GatewayAnswer> Status(EDocument document, CancellationToken cancel) => throw new RuleException("edoc_not_connected");
}

public static class EDocumentGateways
{
    public static void AddEDocumentGateway(this IServiceCollection services, IConfiguration configuration)
    {
        switch (configuration["EDocuments:Provider"])
        {
            case null or "":
                services.AddSingleton<IEDocumentGateway, NoGateway>();
                break;
            case var name:
                throw new InvalidOperationException($"Unknown EDocuments:Provider '{name}'");
        }
    }
}
