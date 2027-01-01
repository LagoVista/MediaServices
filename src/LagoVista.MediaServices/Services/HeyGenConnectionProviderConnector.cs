using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Interfaces;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Services
{
    public interface IHeyGenExecution
    {
        Task<InvokeResult<HttpResponseMessage>> SendAsync(string providerKey, HttpRequestMessage request, CancellationToken ct, System.Action<string> captureProduct = null);
    }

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

        public async Task<InvokeResult<TResponse>> ExecuteAsync<TResponse, TRequest>(string secret, TRequest request, CancellationToken ct)
        {
            if (!(request is HttpRequestMessage message) || typeof(TResponse) != typeof(HttpResponseMessage) ||
                message.RequestUri == null || message.RequestUri.IsAbsoluteUri ||
                !message.RequestUri.OriginalString.StartsWith("v3/", StringComparison.Ordinal) ||
                message.Headers.Host != null || message.Headers.Contains("x-api-key"))
                return InvokeResult<TResponse>.FromError("Expected a relative HeyGen v3 request.");
            using var client = clients.CreateClient("connection-provider-heygen");
            client.BaseAddress = new Uri("https://api.heygen.com/");
            message.Headers.Add("x-api-key", secret);
            try
            {
                var response = await client.SendAsync(message, ct);
                return InvokeResult<TResponse>.Create((TResponse)(object)response);
            }
            finally { message.Headers.Remove("x-api-key"); }
        }
    }
}
