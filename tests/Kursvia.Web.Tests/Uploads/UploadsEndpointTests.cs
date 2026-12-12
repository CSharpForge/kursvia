using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Kursvia.Web.Tests.Uploads;

/// <summary>
/// UPL-010 end to end through the real app and SQL Server: signed-in only, status codes per outcome, owner-scoped (404),
/// resumable, and a finished zip lands in quarantine queued for checking (UPL-004, UPL-005, UPL-011, UPL-012).
/// </summary>
[Trait("Category", "Docker")]
public sealed class UploadsEndpointTests(KursviaFactory app) : IClassFixture<KursviaFactory>
{
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ByteArrayContent Bytes(byte[] data)
    {
        var content = new ByteArrayContent(data);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    private async Task<(HttpClient Client, Guid Id)> Started(long size = 6, Guid? user = null)
    {
        var client = app.ClientFor(user ?? Guid.NewGuid());
        var response = await client.PostAsJsonAsync("/api/uploads", new { title = "Forklift basics", fileName = "forklift.zip", size }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        return (client, body.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Signed_out_requests_are_refused()
    {
        var response = await app.ClientFor(null).PostAsJsonAsync("/api/uploads", new { title = "x", fileName = "x.zip", size = 6 }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Starting_answers_201_with_the_chunk_plan_and_a_location()
    {
        var client = app.ClientFor(Guid.NewGuid());

        var response = await client.PostAsJsonAsync("/api/uploads", new { title = "Forklift basics", fileName = "forklift.zip", size = 10 }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(4, body.GetProperty("chunkSize").GetInt32());
        Assert.Equal(3, body.GetProperty("chunkCount").GetInt32());
        Assert.Equal("Uploading", body.GetProperty("state").GetString());
        Assert.EndsWith($"/api/uploads/{body.GetProperty("id").GetGuid()}", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invalid_title_is_400_and_an_oversized_package_is_413()
    {
        var client = app.ClientFor(Guid.NewGuid());

        var invalid = await client.PostAsJsonAsync("/api/uploads", new { title = "", fileName = "a.zip", size = 6 }, Ct);
        var tooBig = await client.PostAsJsonAsync("/api/uploads", new { title = "Big", fileName = "a.zip", size = 1001 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Contains("at most", (await Json(tooBig)).GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_whole_upload_ends_queued_with_the_zip_in_quarantine()
    {
        var (client, id) = await Started();

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/uploads/{id}/chunks/0", Bytes(Zip[..4]), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/uploads/{id}/chunks/1", Bytes(Zip[4..]), Ct)).StatusCode);
        var complete = await client.PostAsync($"/api/uploads/{id}/complete", null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, complete.StatusCode);
        Assert.Equal("Queued", (await Json(complete)).GetProperty("state").GetString());
        var archive = Path.Combine(app.StorageRoot, "quarantine", id.ToString("N"), "upload.zip");
        Assert.Equal(Zip, await File.ReadAllBytesAsync(archive, Ct));
    }

    [Fact]
    public async Task A_wrong_sized_chunk_is_400_and_an_out_of_order_one_409_with_the_expected_index()
    {
        var (client, id) = await Started(size: 10);

        var wrongSize = await client.PutAsync($"/api/uploads/{id}/chunks/0", Bytes([1, 2, 3]), Ct);
        var outOfOrder = await client.PutAsync($"/api/uploads/{id}/chunks/2", Bytes([1, 2]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, wrongSize.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, outOfOrder.StatusCode);
        Assert.Equal(0, (await Json(outOfOrder)).GetProperty("expectedIndex").GetInt32());
    }

    [Fact]
    public async Task The_status_lets_a_client_resume()
    {
        var (client, id) = await Started(size: 10);
        await client.PutAsync($"/api/uploads/{id}/chunks/0", Bytes([0x50, 0x4B, 0x03, 0x04]), Ct);

        var status = await Json(await client.GetAsync($"/api/uploads/{id}", Ct));

        Assert.Equal(1, status.GetProperty("chunksReceived").GetInt32());
    }

    [Fact]
    public async Task Another_users_upload_is_404_everywhere()
    {
        var (_, id) = await Started();
        var stranger = app.ClientFor(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/uploads/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsync($"/api/uploads/{id}/chunks/0", Bytes(Zip[..4]), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/uploads/{id}/complete", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Completing_with_parts_missing_is_409()
    {
        var (client, id) = await Started();

        var response = await client.PostAsync($"/api/uploads/{id}/complete", null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_finished_upload_that_is_not_a_zip_is_400_and_gone()
    {
        var (client, id) = await Started(size: 4);
        await client.PutAsync($"/api/uploads/{id}/chunks/0", Bytes("<htm"u8.ToArray()), Ct);

        var complete = await client.PostAsync($"/api/uploads/{id}/complete", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, complete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/uploads/{id}", Ct)).StatusCode);
        Assert.False(Directory.Exists(Path.Combine(app.StorageRoot, "quarantine", id.ToString("N"))));
    }
}
