using System.Buffers;
using System.Net;
#if NETSTANDARD2_0
using InMemoryAws.Http.Internal;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// The AWS Query protocol as IAM and STS speak it: form-encoded parameters that name the operation in
/// <c>Action</c>, an XML response, and every refusal as an <c>ErrorResponse</c> document.
/// </summary>
internal static class AwsQueryProtocol
{
    /// <summary>The Content-Type of every response.</summary>
    public const string ContentType = "text/xml";

    /// <summary>
    /// Runs the operation <paramref name="parameters"/> name through <paramref name="dispatch"/>, which writes
    /// its response and answers the request id, or null for an operation the service doesn't have. Only
    /// cancellation escapes: every failure is answered in the protocol.
    /// </summary>
    public static WireResponse Handle(
        string service,
        string xmlNamespace,
        string version,
        Dictionary<string, string> parameters,
        ArrayBufferWriter<byte> output,
        Func<string, string?> dispatch,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!parameters.TryGetValue("Action", out var action) || action.Length == 0)
        {
            return Error(output, xmlNamespace, "MissingAction", "request is missing the `Action` field", HttpStatusCode.BadRequest);
        }

#if NET
        using var activity = WireTracing.Start(service, action);
#endif
        WireResponse response;
        Exception? failure = null;
        try
        {
            var stated = parameters.TryGetValue("Version", out var sent) ? sent : version;
            var requestId = stated == version ? dispatch(action) : null;
            response = requestId is not null
                ? new WireResponse(HttpStatusCode.OK, ContentType, requestId)
                : Error(output, xmlNamespace, "InvalidAction", $"Could not find operation {action} for version {stated}", HttpStatusCode.BadRequest);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AwsServiceException ex)
        {
            failure = ex;
            output.ResetWrittenCount();
            response = Error(output, xmlNamespace, ex.ErrorCode ?? "InternalFailure", ex.Message, ex.StatusCode);
        }
#pragma warning disable CA1031 // Any other failure is an internal error, answered as the service would.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failure = ex;
            output.ResetWrittenCount();
            response = Error(output, xmlNamespace, "InternalFailure", ex.Message, HttpStatusCode.InternalServerError);
        }

#if NET
        WireTracing.Complete(activity, response.Status, failure);
#else
        _ = service;
        _ = failure;
#endif
        return response;
    }

    private static WireResponse Error(IBufferWriter<byte> output, string xmlNamespace, string code, string message, HttpStatusCode status)
    {
        var requestId = WireResponse.NewRequestId();
        var writer = new Utf8XmlWriter(output, entitizeNewLines: true);
        writer.WriteStartElement("ErrorResponse", xmlNamespace);
        writer.WriteStartElement("Error");
        writer.WriteElementString("Type", (int)status >= 500 ? "Receiver" : "Sender");
        writer.WriteElementString("Code", code);
        writer.WriteElementString("Message", SqsWireProtocol.XmlText(message));
        writer.WriteEndElement("Error");
        writer.WriteElementString("RequestId", requestId);
        writer.WriteEndElement("ErrorResponse");
        return new WireResponse(status, ContentType, requestId);
    }
}
