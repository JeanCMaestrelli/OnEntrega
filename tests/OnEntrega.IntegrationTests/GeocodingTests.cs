using System.Net;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using OnEntrega.Application.Maps;
using OnEntrega.Infrastructure.Maps;

namespace OnEntrega.IntegrationTests;

public sealed class GeocodingTests
{
    [Theory]
    [InlineData("82030-240", true)]
    [InlineData("82030240", true)]
    [InlineData(" 82030-240 ", true)]
    [InlineData("82020-000", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("82030", false)]
    [InlineData("CEP 82030-240", false)]
    public void Candidates_must_match_the_requested_postal_code_in_provider_metadata(string? postcode, bool matches)
    {
        // Even a matching CEP in formatted text cannot replace missing/different metadata.
        var candidate = new AddressCandidate(-25.4, -49.3, "Rua Teste, CEP 82030-240", "building", postcode);
        Assert.Equal(matches ? 1 : 0, GeocodingMatches.ForPostalCode([candidate], "82030240").Length);
    }

    [Fact]
    public async Task Geoapify_uses_structured_fields_and_reads_postcode_metadata_without_an_extra_request()
    {
        var handler = new ResponseHandler();
        using var http = new HttpClient(handler);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Maps:Geoapify:ApiKey"] = "test-only-key" }).Build();
        var geocoder = new GeoapifyGeocoder(http, config);
        var results = await geocoder.SearchAsync(new("82030240", "RUA TESTE & OUTRA", "100 A", "CURITIBA", "PR"), default);
        Assert.Equal(1, handler.Calls);
        var query = QueryHelpers.ParseQuery(handler.Uri!.Query);
        Assert.Equal("82030240", query["postcode"]); Assert.Equal("RUA TESTE & OUTRA", query["street"]);
        Assert.Equal("100 A", query["housenumber"]); Assert.Equal("CURITIBA", query["city"]); Assert.Equal("PR", query["state"]);
        Assert.False(query.ContainsKey("text")); Assert.Equal("countrycode:br", query["filter"]);
        Assert.Equal("api.geoapify.com", handler.Uri.Host);
        var matched = Assert.Single(GeocodingMatches.ForPostalCode(results, "82030240"));
        Assert.Equal(-25.42, matched.Latitude); Assert.Equal("82030-240", matched.PostalCode);
        Assert.Equal("building", matched.Precision);
    }

    private sealed class ResponseHandler : HttpMessageHandler
    {
        public Uri? Uri;
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri; Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                {"results":[
                  {"lat":-25.40,"lon":-49.30,"formatted":"Outro bairro, CEP 82020-000","result_type":"building","postcode":"82020-000"},
                  {"lat":-25.42,"lon":-49.32,"formatted":"Rua Teste, CEP 82030-240","result_type":"building","postcode":"82030-240"},
                  {"lat":-25.43,"lon":-49.33,"formatted":"Sem metadado, CEP 82030-240","result_type":"street"}
                ]}
                """, Encoding.UTF8, "application/json") });
        }
    }
}
