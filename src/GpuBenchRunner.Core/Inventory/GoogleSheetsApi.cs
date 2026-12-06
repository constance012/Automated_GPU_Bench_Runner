using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>Reads a tab and writes cells. Tests use a fake.</summary>
public interface ISheetsApi
{
    /// <summary>The account the runner signs in as, for messages ("share the sheet with ...").</summary>
    string Account { get; }

    /// <summary>Every row of a range from row 1, as text; checkboxes read as TRUE / FALSE.</summary>
    Task<IReadOnlyList<IReadOnlyList<string>>> GetRowsAsync(string range, CancellationToken cancellationToken = default);

    /// <summary>Writes the cells as raw values (booleans tick checkboxes) in one request.</summary>
    Task UpdateCellsAsync(IReadOnlyList<CellUpdate> updates, CancellationToken cancellationToken = default);

    /// <summary>
    /// The choices of a cell's drop-down (its data validation, "one of a list"), in the sheet's order; empty when the
    /// cell has no such drop-down.
    /// </summary>
    Task<IReadOnlyList<string>> GetChoicesAsync(string cell, CancellationToken cancellationToken = default);
}

/// <summary>The Google Sheets REST API (v4) for one spreadsheet, signed in as a service account.</summary>
public sealed class GoogleSheetsApi(HttpClient http, GoogleServiceAccount account, string spreadsheetId) : ISheetsApi
{
    private const string BaseUrl = "https://sheets.googleapis.com/v4/spreadsheets/";

    public string Account => account.Email;

    public async Task<IReadOnlyList<IReadOnlyList<string>>> GetRowsAsync(string range, CancellationToken cancellationToken = default)
    {
        // Unformatted values: checkboxes come back as true/false whatever the sheet's locale.
        var url = $"{BaseUrl}{Uri.EscapeDataString(spreadsheetId)}/values/{Uri.EscapeDataString(range)}" +
                  "?majorDimension=ROWS&valueRenderOption=UNFORMATTED_VALUE";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseRows(body);
    }

    public async Task UpdateCellsAsync(IReadOnlyList<CellUpdate> updates, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            valueInputOption = "RAW",
            data = updates.Select(u => new { range = u.Range, values = new[] { new[] { u.Value } } }).ToArray(),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}{Uri.EscapeDataString(spreadsheetId)}/values:batchUpdate")
        {
            Content = JsonContent.Create(payload),
        };
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetChoicesAsync(string cell, CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}{Uri.EscapeDataString(spreadsheetId)}?ranges={Uri.EscapeDataString(cell)}&includeGridData=true" +
                  "&fields=sheets.data.rowData.values.dataValidation";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseChoices(body);
    }

    /// <summary>The <c>ONE_OF_LIST</c> values of the first cell in a <c>spreadsheets.get</c> answer.</summary>
    internal static IReadOnlyList<string> ParseChoices(string json)
    {
        using var doc = JsonDocument.Parse(json);
        try
        {
            var condition = doc.RootElement.GetProperty("sheets")[0].GetProperty("data")[0].GetProperty("rowData")[0]
                .GetProperty("values")[0].GetProperty("dataValidation").GetProperty("condition");
            if (condition.GetProperty("type").GetString() != "ONE_OF_LIST")
                return [];
            return condition.GetProperty("values").EnumerateArray()
                .Select(v => v.TryGetProperty("userEnteredValue", out var value) ? value.GetString() ?? string.Empty : string.Empty)
                .Where(v => v.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
        {
            return []; // no drop-down on that cell
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await account.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new InventoryException($"Could not reach Google Sheets: {ex.Message}", ex) { IsTransient = true };
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InventoryException("Google Sheets did not answer in time.", ex) { IsTransient = true };
        }

        if (response.IsSuccessStatusCode)
            return response;

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var hint = response.StatusCode switch
            {
                HttpStatusCode.Forbidden => $" Share the sheet with {account.Email} as an editor.",
                HttpStatusCode.NotFound => " Check the spreadsheet ID and the tab name.",
                _ => string.Empty,
            };
            throw new InventoryException($"Google Sheets answered {(int)response.StatusCode}: {ErrorText(body)}{hint}")
            {
                IsTransient = IsTransient(response.StatusCode),
            };
        }
    }

    /// <summary>Rows of a <c>values.get</c> answer as text; booleans as TRUE / FALSE, numbers in invariant culture.</summary>
    internal static IReadOnlyList<IReadOnlyList<string>> ParseRows(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("values", out var values))
            return [];

        return values.EnumerateArray()
            .Select(row => (IReadOnlyList<string>)row.EnumerateArray().Select(CellText).ToList())
            .ToList();

        static string CellText(JsonElement cell) => cell.ValueKind switch
        {
            JsonValueKind.True => "TRUE",
            JsonValueKind.False => "FALSE",
            JsonValueKind.String => cell.GetString() ?? string.Empty,
            JsonValueKind.Number => cell.GetDouble().ToString(CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    /// <summary>Google's error message from an error body, or the body itself.</summary>
    internal static string ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message))
                    return message.GetString() ?? body;
                if (error.ValueKind == JsonValueKind.String)
                {
                    var description = root.TryGetProperty("error_description", out var d) ? $" ({d.GetString()})" : string.Empty;
                    return error.GetString() + description;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON: show it as is.
        }

        return body.Length > 300 ? body[..300] + "…" : body;
    }

    /// <summary>Worth trying again: rate limits and Google's own errors.</summary>
    internal static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)status >= 500;
}
