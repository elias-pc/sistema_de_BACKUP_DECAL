using BackupOffice.Agent.Service.Configuration;
using BackupOffice.Contracts;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BackupOffice.Agent.Service.Infrastructure
{
    public sealed class JsonHttpClient : IDisposable
    {
        private readonly HttpClient client;

        public JsonHttpClient(AgentSettings settings)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            client = new HttpClient
            {
                BaseAddress = new Uri(settings.ServerBaseUrl.TrimEnd('/') + ApiConstants.VersionPrefix + "/"),
                Timeout = TimeSpan.FromMinutes(5)
            };
        }

        public async Task<TResponse> PostAsync<TRequest, TResponse>(
            string path,
            TRequest request,
            string token,
            CancellationToken cancellationToken)
        {
            using (var message = CreateJsonRequest(HttpMethod.Post, path, request, token))
            using (var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                {
                    return Deserialize<TResponse>(stream);
                }
            }
        }

        public async Task PostAsync<TRequest>(
            string path,
            TRequest request,
            string token,
            CancellationToken cancellationToken)
        {
            using (var message = CreateJsonRequest(HttpMethod.Post, path, request, token))
            using (var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
            }
        }

        public async Task<FileUploadStatus> PutChunkAsync(
            string path,
            byte[] buffer,
            int count,
            string token,
            CancellationToken cancellationToken)
        {
            using (var message = new HttpRequestMessage(HttpMethod.Put, path))
            {
                message.Content = new ByteArrayContent(buffer, 0, count);
                message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                AddToken(message, token);
                using (var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        return Deserialize<FileUploadStatus>(stream);
                    }
                }
            }
        }

        public async Task<TResponse?> GetAsync<TResponse>(
            string path,
            string token,
            CancellationToken cancellationToken)
            where TResponse : class
        {
            using (var message = new HttpRequestMessage(HttpMethod.Get, path))
            {
                AddToken(message, token);
                using (var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NoContent)
                    {
                        return null;
                    }

                    response.EnsureSuccessStatusCode();
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        return Deserialize<TResponse>(stream);
                    }
                }
            }
        }

        private static HttpRequestMessage CreateJsonRequest<T>(
            HttpMethod method,
            string path,
            T value,
            string token)
        {
            var message = new HttpRequestMessage(method, path)
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value))
            };
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            AddToken(message, token);
            return message;
        }

        private static T Deserialize<T>(Stream stream)
        {
            return JsonSerializer.Deserialize<T>(stream)
                ?? throw new InvalidDataException("El servidor devolvió JSON vacío o inválido.");
        }

        private static void AddToken(HttpRequestMessage message, string token)
        {
            if (!string.IsNullOrWhiteSpace(token))
            {
                message.Headers.TryAddWithoutValidation(ApiConstants.AgentTokenHeader, token);
            }
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}
