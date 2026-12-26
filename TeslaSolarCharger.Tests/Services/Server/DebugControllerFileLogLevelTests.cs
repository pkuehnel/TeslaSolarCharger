using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TeslaSolarCharger.Server.Controllers;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

public class DebugControllerFileLogLevelTests(ITestOutputHelper outputHelper) : TestBase(outputHelper)
{
    [Fact]
    public void GetFileLogLevel_ReturnsTheLevelOfTheFileLogLevelService()
    {
        Mock.Mock<IFileLogLevelService>().Setup(x => x.GetFileLogLevel()).Returns("Debug");

        var result = Assert.IsType<OkObjectResult>(Mock.Create<DebugController>().GetFileLogLevel());

        Assert.Equal("Debug", Assert.IsType<DtoValue<string>>(result.Value).Value);
    }

    [Fact]
    public async Task SetFileLogLevel_PassesTheLevelToTheFileLogLevelService()
    {
        var result = await Mock.Create<DebugController>().SetFileLogLevel("Verbose");

        Assert.IsType<OkResult>(result);
        Mock.Mock<IFileLogLevelService>().Verify(x => x.SetFileLogLevel("Verbose"), Times.Once);
    }
}
