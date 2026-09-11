using BackupOffice.Agent.Service.Configuration;
using BackupOffice.Contracts;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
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
            var serverUri = new Uri(settings.ServerBaseUrl.TrimEnd('/') + ApiConstants.VersionPrefix + "/");
            var ipv4Address = Dns.GetHostAddresses(serverUri.Host)
                .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork);
            if (ipv4Address is null)
            {
                throw new InvalidOperationException("No se encontró una dirección IPv4 para el servidor " + serverUri.Host + ".");
            }

            if (string.IsNullOrWhiteSpace(settings.ServerCertificateThumbprint))
            {
                throw new InvalidOperationException("No se configuró la huella del certificado del servidor.");
            }

            var certificateThumbprint = NormalizeThumbprint(settings.ServerCertificateThumbprint);
            var endpoint = new UriBuilder(serverUri) { Host = ipv4Address.ToString() }.Uri;
            var handler = new HttpClientHandler { UseProxy = false };
            handler.ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate is null ||
                    !string.Equals(
                        NormalizeThumbprint(certificate.GetCertHashString()),
                        certificateThumbprint,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                // La conexión se realiza a la IPv4 resuelta; la huella fijada sustituye únicamente
                // la coincidencia de nombre y se rechaza cualquier error de cadena.
                return errors == SslPolicyErrors.None || errors == SslPolicyErrors.RemoteCertificateNameMismatch;
            };
            client = new HttpClient(handler)
            {
                BaseAddress = endpoint,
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

        private static string NormalizeThumbprint(string thumbprint)
        {
            return thumbprint.Replace(" ", string.Empty).Trim();
        }

        public void Dispose()
        {
            client.Dispose();
        }
    }
}
