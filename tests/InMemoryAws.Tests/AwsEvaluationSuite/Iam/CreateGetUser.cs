// Translated from behavioral/iam/check_create_get_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-get-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateGetUser
{
    /// <summary>
    /// CreateUser -&gt; GetUser returns consistent configuration.
    /// </summary>
    [Test]
    [DisplayName("iam.create-get-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        var resp = await iam.GetUserAsync(new GetUserRequest { UserName = name });
        var user = resp.User;
        Ensure(user.UserName == name, $"expected UserName {Py.Repr(name)}, got {Py.Repr(user.UserName)}");
        var expectedArn = $"arn:aws:iam::{accountId}:user/{name}";
        Ensure(user.Arn == expectedArn, $"expected Arn {Py.Repr(expectedArn)}, got {Py.Repr(user.Arn)}");
        Ensure(user.Path == "/", $"expected Path '/', got {Py.Repr(user.Path)}");
    }
}
