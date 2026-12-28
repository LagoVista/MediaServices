using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Interfaces;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Services
{
    public sealed class HeyGenConnectionProviderConnector : IConnectionProviderConnector
    {
        private readonly IHttpClientFactory clients;

        public HeyGenConnectionProviderConnector(IHttpClientFactory clients)
        {
            this.clients = clients;
        }

        public string ConnectorType => "heygen";
        public string DisplayName => "HeyGen";

        public async Task<InvokeResult> TestAsync(string secret, CancellationToken ct)
        {
            try
            {
                using var client = clients.CreateClient("connection-provider-heygen");
                client.BaseAddress = new Uri("https://api.heygen.com/");
                client.Timeout = TimeSpan.FromSeconds(30);
                using var request = new HttpRequestMessage(HttpMethod.Get, "/v3/voices");
                request.Headers.Add("x-api-key", secret);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                return response.IsSuccessStatusCode ? InvokeResult.Success :
                    InvokeResult.FromError("HeyGen connection test failed: HTTP " + (int)response.StatusCode + ". Verify the environment credential and permissions.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { return InvokeResult.FromError("HeyGen connection test failed. Verify the endpoint and try again."); }
        }

        public Task<InvokeResult<TResponse>> ExecuteAsync<TResponse, TRequest>(string secret, TRequest request, CancellationToken ct) =>
            Task.FromResult(InvokeResult<TResponse>.FromError("HeyGen typed execution has not been migrated to Connection Providers."));
    }
}
