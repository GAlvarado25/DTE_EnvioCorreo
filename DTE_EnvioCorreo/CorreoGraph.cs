using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Identity.Client;
using Newtonsoft.Json;

namespace DTE_EnvioCorreo
{
    public static class CorreoGraph
    {
        private static readonly HttpClient httpClient = new HttpClient();
        private static IConfidentialClientApplication app;

        /// <summary>
        /// Envía un correo HTML vía Graph API con los archivos indicados como adjuntos.
        /// Lanza excepción si el envío falla (el llamador decide cómo registrarlo).
        /// </summary>
        public static async Task EnviarAsync(string empresa, string destinatario, string asunto,
            string cuerpoHtml, List<string> rutasAdjuntos)
        {
            var clientId = ConfigurationManager.AppSettings["GraphClientId"];
            var clientSecret = ConfigurationManager.AppSettings["GraphClientSecret"];
            var tenantId = ConfigurationManager.AppSettings["GraphTenantId"];
            var remitente = ConfigurationManager.AppSettings["CorreoRemitente"];

            // Se reutiliza la misma instancia para que MSAL guarde el token en caché (~1 hora)
            if (app == null)
            {
                app = ConfidentialClientApplicationBuilder
                    .Create(clientId)
                    .WithClientSecret(clientSecret)
                    .WithTenantId(tenantId)
                    .Build();
            }

            var scopes = new[] { "https://graph.microsoft.com/.default" };
            var tokenResult = await app.AcquireTokenForClient(scopes).ExecuteAsync();

            var adjuntos = new List<object>();
            long totalBytes = 0;

            // Archivos de la factura (PDF y JSON)
            foreach (var ruta in rutasAdjuntos)
            {
                totalBytes += new FileInfo(ruta).Length;
                // sendMail con adjuntos directos acepta hasta ~3 MB en total (la petición máxima es 4 MB en base64)
                if (totalBytes > 3 * 1024 * 1024)
                    throw new Exception($"Los adjuntos superan 3 MB ({totalBytes / 1024} KB), Graph no permite enviarlos directo");

                adjuntos.Add(new
                {
                    odata_type = "#microsoft.graph.fileAttachment",
                    name = Path.GetFileName(ruta),
                    contentType = ruta.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                        ? "application/pdf" : "application/json",
                    isInline = false,
                    contentBytes = Convert.ToBase64String(File.ReadAllBytes(ruta))
                });
            }

            var emailPayload = new
            {
                message = new
                {
                    subject = asunto,
                    from = new { emailAddress = new { name = empresa, address = remitente } },
                    body = new { contentType = "HTML", content = cuerpoHtml },
                    toRecipients = new[] { new { emailAddress = new { address = destinatario } } },
                    attachments = adjuntos
                },
                saveToSentItems = false
            };

            var json = JsonConvert.SerializeObject(emailPayload);
            json = json.Replace("odata_type", "@odata.type"); // Graph API requiere @ en la propiedad

            var solicitud = new HttpRequestMessage(HttpMethod.Post,
                $"https://graph.microsoft.com/v1.0/users/{remitente}/sendMail")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            solicitud.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenResult.AccessToken);

            var respuesta = await httpClient.SendAsync(solicitud);

            if (!respuesta.IsSuccessStatusCode)
            {
                var error = await respuesta.Content.ReadAsStringAsync();
                throw new Exception($"Error Graph API ({respuesta.StatusCode}): {error}");
            }
        }
    }
}
