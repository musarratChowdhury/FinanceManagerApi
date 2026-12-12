using FinanceManagerApi.Controllers;
using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace FinanceManagerApi.Moq;

/// <summary>
/// The currency-setting contract at the controller boundary: what the web app
/// actually sends (an already-quoted JSON string) has to survive validation and be
/// stored in exactly one canonical form, because the client compares what it saved
/// with what it reads back.
/// </summary>
public class SettingsCurrencyTests
{
    private const string Key = SettingKeys.Currency;

    private static (SettingsController Controller, FakeSettingsService Settings) Build()
    {
        var settings = new FakeSettingsService();
        return (new SettingsController(settings), settings);
    }

    private static UpdateSettingDto Body(string value) => new() { Value = value };

    [Theory]
    [InlineData("\"USD\"")] // what SettingsService.setString sends: JSON.stringify(code)
    [InlineData("USD")]     // a bare code, which the API also accepts
    [InlineData("usd")]
    [InlineData("  Usd  ")]
    public async Task Saves_the_canonical_upper_case_code_whatever_form_arrives(string incoming)
    {
        var (controller, settings) = Build();

        var result = await controller.Put(Key, Body(incoming), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("\"USD\"", await settings.GetValueAsync(Key));
    }

    [Theory]
    [InlineData("US")]
    [InlineData("USDD")]
    [InlineData("U5D")]
    [InlineData("$")]
    [InlineData("")]
    [InlineData("\"\"")]
    public async Task Rejects_anything_that_is_not_three_letters(string incoming)
    {
        var (controller, settings) = Build();

        var result = await controller.Put(Key, Body(incoming), CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("three-letter currency code", badRequest.Value as string);
        Assert.Null(await settings.GetValueAsync(Key));
    }

    [Fact]
    public async Task Accepts_a_well_formed_code_it_has_never_heard_of()
    {
        // No ISO whitelist on purpose: the client owns the symbol catalogue, so a
        // new currency must not need an API release.
        var (controller, settings) = Build();

        var result = await controller.Put(Key, Body("\"XYZ\""), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("\"XYZ\"", await settings.GetValueAsync(Key));
    }

    [Fact]
    public async Task Reading_an_unset_currency_is_a_404_which_the_client_reads_as_default()
    {
        var (controller, _) = Build();

        var result = await controller.Get(Key, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task Reset_deletes_the_setting_so_the_default_applies()
    {
        var settings = new FakeSettingsService([
            new KeyValuePair<string, string>(Key, "\"USD\""),
        ]);
        var controller = new SettingsController(settings);

        var result = await controller.Delete(Key, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.Null(await settings.GetValueAsync(Key));
    }
}
