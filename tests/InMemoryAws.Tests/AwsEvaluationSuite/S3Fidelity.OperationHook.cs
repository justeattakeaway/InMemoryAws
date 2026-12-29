using Amazon.Runtime.Internal;
using Amazon.S3;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// botocore's <c>before-sign.s3.{Operation}</c> event for one operation, named by its request type: a
/// client whose requests of that type run a handler only while <see cref="During"/> has one registered.
/// </summary>
public sealed class S3OperationHook<TRequest>
{
    private Action<IRequest>? _handler;

    public S3OperationHook(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Client = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is TRequest)
            {
                _handler?.Invoke(request);
            }
        });
    }

    /// <summary>The check's client, which signs requests as usual outside <see cref="During"/>.</summary>
    public AmazonS3Client Client { get; }

    /// <summary>
    /// <c>s3.meta.events.register(hook, handler)</c>, the call, then <c>unregister</c> in a <c>finally</c>.
    /// </summary>
    public async Task<T> During<T>(Action<IRequest> handler, Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        _handler = handler;
        try
        {
            return await call();
        }
        finally
        {
            _handler = null;
        }
    }
}
