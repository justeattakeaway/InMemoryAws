// Translated from behavioral/iam/check_user_name_over_64_chars_rejected_and_64_char_user_signs_as_itself.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-name-over-64-chars-rejected-and-64-char-user-signs-as-itself</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserNameOver64CharsRejectedAnd64CharUserSignsAsItself
{
    private const string Check = "user-name-over-64-chars-rejected-and-64-char-user-signs-as-itself";

    /// <summary>
    /// CreateUser refuses a 65-character name and creates nothing, while a user named with exactly 64
    /// characters is created and its own access key signs requests that IAM resolves to it.
    /// </summary>
    [Test]
    [DisplayName("iam.user-name-over-64-chars-rejected-and-64-char-user-signs-as-itself")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-behav-u64-");
        Ensure(baseValue.Length < 64, $"generated base name is {baseValue.Length} characters");
        var atLimit = baseValue + (new string('q', 64 - baseValue.Length));
        var over = atLimit + "w";
        Ensure((atLimit.Length, over.Length) == (64, 65), $"{atLimit.Length}, {over.Length}");

        // Registered first so an over-long user a target wrongly creates is still removed.
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = over }), "NoSuchEntity"));
        var got = await Declined(() => iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = over,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        }));
        Ensure(
            got == ("ValidationError", "1 validation error detected: Value at 'userName' failed to satisfy constraint: Member must have length less than or equal to 64"),
            $"65-character CreateUser refused with {Py.Repr(got)}");
        // Reads take names up to 128 characters, so the refused name reads as absent, not invalid.
        var absent = await Declined(() => iam.GetUserAsync(new GetUserRequest { UserName = over }));
        Ensure(absent == ("NoSuchEntity", $"The user with name {over} cannot be found."), $"GetUser of the refused name answered {Py.Repr(absent)}");

        var made = (await iam.CreateUserAsync(new CreateUserRequest { UserName = atLimit, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = atLimit }), "NoSuchEntity"));
        var arn = made.Arn;
        Ensure(arn == $"arn:aws:iam::{ctx.Account}:user/{atLimit}", $"CreateUser ARN {Py.Repr(arn)}");
        Ensure(made.UserName == atLimit, $"CreateUser echoed {Py.Repr(made.UserName)}");
        Ensure(Py.FullMatch(@"[\w]{16,128}", made.UserId).Success, $"UserId shape {made.UserId.Length}");

        JsonNode? statement = new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = arn };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = atLimit,
            PolicyName = "read-self",
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()) }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = atLimit, PolicyName = "read-self" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = atLimit })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = atLimit, AccessKeyId = keyId }),
            "NoSuchEntity"));
        Ensure(key.UserName == atLimit, $"CreateAccessKey answered for {Py.Repr(key.UserName)}");

        var signer = ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));
        // With no UserName, GetUser answers for the principal that signed the request.
        User caller = (await SignedIn(() => signer.GetUserAsync(new GetUserRequest()))).User;
        Ensure(
            (caller.UserName, caller.Arn, caller.UserId) == (atLimit, arn, made.UserId),
            $"the 64-character user's key resolved to {Py.Repr(caller.UserName)} / {Py.Repr(caller.Arn)}");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; it raises itself if `fn` succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Declined<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, reply => $"expected a refusal, got a successful reply {Py.Repr(reply)}");

    /// <summary>
    /// Call `fn` until IAM accepts a just-created key and its policy; ten attempts at most.
    /// </summary>
    private static async Task<T> SignedIn<T>(Func<Task<T>> fn)
    {
        var wait = 1.0;
        AmazonServiceException? failure = null;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                failure = exc;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail($"the new key was never accepted within 10 attempts: {failure?.Message}");
    }
}
