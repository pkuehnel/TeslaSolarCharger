using System;
using System.Collections.Generic;
using System.Net.Http;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using MudBlazor.Services;
using MudExtensions.Services;
using TeslaSolarCharger.Client.Components;
using TeslaSolarCharger.Client.Helper.Contracts;
using TeslaSolarCharger.Shared;
using Xunit;

namespace TeslaSolarCharger.Tests.Components;

/// <summary>
/// A bool? setting where null means "use the default" needs a checkbox that can return to undecided.
/// </summary>
public class GenericInputTriStateTests : Bunit.TestContext
{
    private readonly Model _model = new();

    private class Model
    {
        public bool? Undecidable { get; set; }

        public bool Decided { get; set; }
    }

    public GenericInputTriStateTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddMudExtensions();
        Services.AddSharedDependencies();
        Services.AddSingleton(new Mock<IJavaScriptWrapper>().Object);
        Services.AddSingleton(new HttpClient { BaseAddress = new Uri("http://localhost/"), });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ANullableCheckboxIsTriStateOnlyWhenRequested(bool triState, bool expected)
    {
        var input = Render<GenericInput<bool?>>(parameters => parameters
            .Add(p => p.For, () => _model.Undecidable)
            .Add(p => p.TriState, triState));

        Assert.Equal(expected, input.FindComponent<MudCheckBox<bool?>>().Instance.TriState);
    }

    [Fact]
    public void ANonNullableCheckboxIgnoresTriState()
    {
        var input = Render<GenericInput<bool>>(parameters => parameters
            .Add(p => p.For, () => _model.Decided)
            .Add(p => p.TriState, true));

        Assert.False(input.FindComponent<MudCheckBox<bool>>().Instance.TriState);
    }

    [Fact]
    public void ATriStateCheckboxCanReturnToUndecided()
    {
        _model.Undecidable = false;
        var input = Render<GenericInput<bool?>>(parameters => parameters
            .Add(p => p.For, () => _model.Undecidable)
            .Add(p => p.TriState, true));

        var values = new List<bool?>();
        for (var i = 0; i < 3; i++)
        {
            input.Find("input[type=checkbox]").Change(true);
            values.Add(_model.Undecidable);
        }

        //MudBlazor cycles false -> undecided -> true -> false
        Assert.Equal(new bool?[] { null, true, false, }, values);
    }
}
