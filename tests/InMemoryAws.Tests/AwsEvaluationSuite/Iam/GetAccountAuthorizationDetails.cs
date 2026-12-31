// Translated from behavioral/iam/check_get_account_authorization_details.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-account-authorization-details</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccountAuthorizationDetails
{
    private const string Check = "get-account-authorization-details";

    /// <summary>
    /// GetAccountAuthorizationDetails lists the just-created user, Filter=['Role'] returns empty user,
    /// group and policy lists, and a zero-permission user gets AccessDenied and the exact no-policy
    /// message.
    /// </summary>
    [Test]
    [DisplayName("iam.get-account-authorization-details")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("authuser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        // The .NET SDK answers null for an empty list, so whether its member was sent is read off the wire.
        var (_, text) = await PostForm(ctx, AwsServiceType.Iam, "Action=GetAccountAuthorizationDetails&Version=2010-05-08");
        var full = XElement.Parse(text);

        foreach (var key in new[] { "UserDetailList", "GroupDetailList", "RoleDetailList", "Policies" })
        {
            Ensure(FindText(full, key) is not null, $"missing {Py.Repr(key)} in GetAccountAuthorizationDetails response");
        }

        var users = new List<UserDetail>();
        await foreach (var page in iam.Paginators.GetAccountAuthorizationDetails(new GetAccountAuthorizationDetailsRequest { Filter = ["User"] }).Responses)
        {
            foreach (var u in (page.UserDetailList ?? []))
            {
                users.Add(u);
            }
        }

        Ensure(users.Any(u => u.UserName == userName), "expected the just-created user to appear in UserDetailList");

        var filtered = await iam.GetAccountAuthorizationDetailsAsync(new GetAccountAuthorizationDetailsRequest { Filter = ["Role"] });
        Ensure(Py.Equal((filtered.UserDetailList ?? []), Array.Empty<object>()), "Filter=['Role'] must exclude UserDetailList");
        Ensure(Py.Equal((filtered.GroupDetailList ?? []), Array.Empty<object>()), "Filter=['Role'] must exclude GroupDetailList");
        Ensure(Py.Equal((filtered.Policies ?? []), Array.Empty<object>()), "Filter=['Role'] must exclude Policies");

        var (unpriv, unprivArn) = await UnprivilegedClient(ctx);
        var (code, message) = await ErrorOncePropagated(
            () => unpriv.GetAccountAuthorizationDetailsAsync(new GetAccountAuthorizationDetailsRequest()),
            BudgetS(ctx, 90.0));
        Ensure(code == "AccessDenied", $"expected AccessDenied for a zero-permission caller, got {code}");
        // Only the authorization id AWS appends varies per call.
        Ensure(
            message == NoPolicyDenial(unprivArn, "GetAccountAuthorizationDetails", message),
            $"expected AWS's no-policy denial of iam:GetAccountAuthorizationDetails; got {Py.Repr(message)}");
    }

    /// <summary>
    /// AWS's refusal of `user_arn`, which no policy grants `action`. It ends with a per-request
    /// authorization id, given twice (in a console URL and on its own), the only part read back from
    /// `message`.
    /// </summary>
    private static string NoPolicyDenial(string userArn, string action, string message)
    {
        var found = Py.Search(@"\. Go to https://[a-z0-9-]+\.console\.aws\.amazon\.com/iam/home\?region=[a-z0-9-]+#/authorization-details/(\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \1\Z", message ?? "");
        var head = $"User: {userArn} is not authorized to perform: iam:{action} on resource: * because no identity-based policy allows the iam:{action} action";
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// Call fn(); return the botocore (Code, Message) of the ClientError it raises. An unexpected SUCCESS
    /// raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// A brand-new IAM user with ZERO attached permissions + a minted access key, returned as (an IAM
    /// client authenticated as that user, its ARN). A fresh IAM principal implicit-denies everything, so
    /// any call through it is expected AccessDenied. Cleanup is registered.
    /// </summary>
    private static async Task<(AmazonIdentityManagementServiceClient, string)> UnprivilegedClient(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("nopriv-");
        var userArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User.Arn;

        async Task Cleanup()
        {
            try
            {
                foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = k.AccessKeyId });
                }
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);
        var created = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var creds = new BasicAWSCredentials(created.AccessKeyId, created.SecretAccessKey);
        return (ctx.IamClient(credentials: creds), userArn);
    }

    /// <summary>
    /// `_error(fn)`, retrying the two access-key propagation-lag codes until a deadline. IAM's replica of a
    /// new key can lag STS's, so the call under test itself is polled; a timeout raises.
    /// </summary>
    private static async Task<(string, string)> ErrorOncePropagated<T>(Func<Task<T>> fn, double timeoutS = 90, int intervalS = 3)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var got = await Error(fn);

        while (got.Item1 is "InvalidClientTokenId" or "InvalidAccessKeyId")
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail(
                    $"unprivileged access key not recognized by iam within {timeoutS}s (still {Py.Repr(got.Item1)}); cannot distinguish AccessDenied from unpropagated credentials");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            got = await Error(fn);
        }

        return got;
    }
}
