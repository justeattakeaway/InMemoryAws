using System.Buffers;
#if NETSTANDARD2_0
using InMemoryAws.Http.Internal;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// STS's wire protocol, <see cref="AwsQueryProtocol">AWS Query</see>. The library and the server both answer
/// STS requests through it.
/// </summary>
internal static partial class StsWireProtocol
{
    /// <summary>The API version that tells an STS request from another service's.</summary>
    public const string Version = "2011-06-15";

    private const string XmlNamespace = "https://sts.amazonaws.com/doc/2011-06-15/";

    /// <summary>Runs the STS request in <paramref name="parameters"/>, made as <paramref name="request"/> was, against <paramref name="cloud"/>.</summary>
    public static WireResponse Handle(
        Dictionary<string, string> parameters,
        AwsSignedRequest request,
        InMemoryAwsCloud cloud,
        ArrayBufferWriter<byte> output,
        CancellationToken cancellationToken = default) =>
        AwsQueryProtocol.Handle(
            cloud,
            "STS",
            AwsServiceName.Sts,
            XmlNamespace,
            Version,
            parameters,
            output,
            (action, call) =>
            {
                var caller = AwsCallerResolver.Resolve(cloud, request, namesDeleted: action == "GetCallerIdentity", call);
                return TryDispatch(action, new QueryParameters(parameters), new InternalStsClient(cloud, caller, call), output);
            },
            cancellationToken);
}
