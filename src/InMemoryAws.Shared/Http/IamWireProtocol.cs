using System.Buffers;
#if NETSTANDARD2_0
using InMemoryAws.Http.Internal;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// IAM's wire protocol, <see cref="AwsQueryProtocol">AWS Query</see>. The library and the server both answer
/// IAM requests through it.
/// </summary>
internal static partial class IamWireProtocol
{
    /// <summary>The API version that tells an IAM request from another service's.</summary>
    public const string Version = "2010-05-08";

    private const string XmlNamespace = "https://iam.amazonaws.com/doc/2010-05-08/";

    /// <summary>Runs the IAM request in <paramref name="parameters"/>, made as <paramref name="request"/> was, against <paramref name="cloud"/>.</summary>
    public static WireResponse Handle(
        Dictionary<string, string> parameters,
        AwsSignedRequest request,
        InMemoryAwsCloud cloud,
        ArrayBufferWriter<byte> output,
        CancellationToken cancellationToken = default) =>
        AwsQueryProtocol.Handle(
            cloud,
            "IAM",
            AwsServiceName.Iam,
            XmlNamespace,
            Version,
            parameters,
            output,
            (action, call) =>
            {
                var client = new InternalIamClient(cloud, AwsCallerResolver.Resolve(cloud, request, call: call), call);
                lock (cloud.Iam.Gate)
                {
                    return TryDispatch(action, new QueryParameters(parameters), client, output);
                }
            },
            cancellationToken);
}
