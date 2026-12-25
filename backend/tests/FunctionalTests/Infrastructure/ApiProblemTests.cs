using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class ApiProblemTests
{
    [Theory]
    [InlineData("VALIDATION_ERROR", 400)]
    [InlineData("VALIDATION_ERROR:name_invalid", 400)]
    [InlineData("VALIDATION_ERRORS_PENDING", 500)]
    public void OnlyTheValidationErrorFamily_IsABadRequest(string code, int status)
    {
        var services = new ServiceCollection()
            .AddSingleton(new FailureStatusRegistry([]))
            .BuildServiceProvider();

        var result = ApiProblem.FromFailure(
            FailureProvider.CreateFailure(code), new DefaultHttpContext { RequestServices = services });

        ((IStatusCodeHttpResult)result).StatusCode.Should().Be(status);
    }
}
