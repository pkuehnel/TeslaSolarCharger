using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using MudBlazor.Services;
using MudExtensions.Services;
using TeslaSolarCharger.Client.Components;
using TeslaSolarCharger.Client.Helper.Contracts;
using TeslaSolarCharger.Client.Pages;
using TeslaSolarCharger.Shared;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using Xunit;

namespace TeslaSolarCharger.Tests.Components;

/// <summary>
/// bool? settings whose help text offers "leave undecided" need a tri-state checkbox, otherwise a user who clicked it
/// once can never return to the default.
/// </summary>
public class BaseConfigurationPageTests : Bunit.TestContext
{
    public BaseConfigurationPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddMudExtensions();
        Services.AddSharedDependencies();
        var httpClientHelper = new Mock<IHttpClientHelper>();
        httpClientHelper
            .Setup(x => x.SendGetRequestWithSnackbarAsync<DtoBaseConfiguration>("/api/BaseConfiguration/GetBaseConfiguration",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DtoBaseConfiguration());
        Services.AddSingleton(httpClientHelper.Object);
        Services.AddSingleton(Mock.Of<IJavaScriptWrapper>());
        Services.AddSingleton(new HttpClient { BaseAddress = new Uri("http://localhost/"), });
    }

    [Theory]
    [InlineData(nameof(BaseConfigurationBase.GetVehicleDataViaBle))]
    [InlineData(nameof(BaseConfigurationBase.PersistFileLogLevel))]
    public async Task UndecidableCheckboxesCanReturnToUndecided(string propertyName)
    {
        //Sections like value sources, HTTPS or learned energy load their own data and are not under test
        ComponentFactories.AddStub(type => type.Namespace?.StartsWith("TeslaSolarCharger.Client.Components") == true
                                           && !(type.IsGenericType && type.GetGenericTypeDefinition() is var definition
                                                && (definition == typeof(GenericInput<>) || definition == typeof(EditFormComponent<>))));
        var page = Render<BaseConfiguration>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindComponents<GenericInput<bool?>>()));
        //The advanced settings are only rendered while their panel is open
        foreach (var panel in page.FindComponents<MudExpansionPanel>())
        {
            await page.InvokeAsync(() => panel.Instance.ExpandAsync());
        }

        var input = page.FindComponents<GenericInput<bool?>>()
            .Single(i => i.Instance.For!.Body.ToString().EndsWith("." + propertyName));

        Assert.True(input.Instance.TriState);
    }
}
