using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.ServiceProcess;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace DTE_EnvioCorreo
{
    public partial class DTE_EnvioCorreo : ServiceBase
    {
        private static bool Activo = false;
        private static DateTime ultimoAvisoSinAcceso = DateTime.MinValue;

        public DTE_EnvioCorreo()
        {
            InitializeComponent();
        }

        protected override void OnStart(string[] args)
        {
            if (double.TryParse(ConfigurationManager.AppSettings["IntervaloMs"], out var intervalo))
                t_tiempo.Interval = intervalo;

            t_tiempo.Start();
        }

        protected override void OnStop()
        {
            t_tiempo.Stop();
        }

        private void t_tiempo_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            Task.Run(async () => await EnvioFacturas());
        }

        public async Task EnvioFacturas()
        {
            if (Activo)
            {
                return; // Si el proceso ya está activo, no hacemos nada
            }

            Activo = true;
            try
            {
                // Si el servicio no puede leer la carpeta de archivos (cuenta sin permiso a \\ena o red caída)
                // File.Exists responde "no existe" y todo quedaría como SIN_ARCHIVO. Se detiene el ciclo sin
                // registrar nada; cuando vuelva el acceso, los documentos se envían normalmente.
                var raiz = ConfigurationManager.AppSettings["RutaArchivos"];
                if (!Directory.Exists(raiz))
                {
                    var ahora = DateTime.Now;
                    if ((ahora - ultimoAvisoSinAcceso).TotalMinutes >= 30)
                    {
                        ultimoAvisoSinAcceso = ahora;
                        EventLog.WriteEntry(
                            $"No hay acceso a la carpeta de archivos '{raiz}' con la cuenta " +
                            $"'{System.Security.Principal.WindowsIdentity.GetCurrent().Name}'. No se envía ningún correo " +
                            "hasta que haya acceso. Revise la cuenta con la que corre el servicio.",
                            EventLogEntryType.Error);
                    }
                    return;
                }

                var maxIntentos = int.Parse(ConfigurationManager.AppSettings["MaxIntentos"]);
                var fechaInicio = DateTime.Parse(ConfigurationManager.AppSettings["FechaInicio"]);

                var pendientes = Datos.ObtenerPendientes(maxIntentos, fechaInicio);

                foreach (var factura in pendientes)
                {
                    await ProcesarFactura(factura);
                }

                // Reenvíos pedidos desde EVA (botón "Reenviar Correo")
                foreach (var reenvio in Datos.ObtenerReenvios(maxIntentos))
                {
                    await ProcesarFactura(reenvio);
                }
            }
            catch (Exception ex)
            {
                EventLog.WriteEntry($"Error general en ciclo de envío: {ex.Message}", EventLogEntryType.Error);
            }
            finally
            {
                Activo = false;
            }
        }

        private async Task ProcesarFactura(FacturaPendiente factura)
        {
            try
            {
                if (factura.TipoR != "V" && factura.TipoR != "A" && factura.TipoR != "R")
                    return; // Solo se envían facturas (V), anulaciones (A) y eventos de retorno (R)

                // Sin correo no se intenta ni se registra nada (el procedimiento ya las excluye;
                // esto es solo por seguridad). Si luego le agregan correo al cliente, se envía.
                if (string.IsNullOrWhiteSpace(factura.Email))
                    return;

                var adjuntos = BuscarArchivos(factura);
                if (adjuntos == null)
                {
                    // El PDF/JSON puede tardar en escribirse en el servidor después de certificar.
                    // Mientras no pase el tiempo de espera NO se registra intento: se reintenta en el próximo ciclo.
                    var minutosEspera = int.TryParse(ConfigurationManager.AppSettings["MinutosEsperaArchivos"], out var m) ? m : 30;
                    if ((DateTime.Now - factura.FechaCertificacion).TotalMinutes < minutosEspera)
                        return;

                    Datos.Registrar(factura, "SIN_ARCHIVO",
                        $"No se encontró PDF y JSON {NombreArchivo(factura)} en sucursal {factura.Sucursal}");
                    return;
                }

                var asunto = ConstruirAsunto(factura);
                var cuerpo = ConstruirCuerpo(factura, adjuntos);
                var destinatario = factura.Email;

                // Modo pruebas: si CorreoPruebas tiene valor, TODO se envía ahí (nunca al cliente)
                // y el destinatario real se indica en el asunto. En producción debe quedar vacío.
                var correoPruebas = (ConfigurationManager.AppSettings["CorreoPruebas"] ?? "").Trim();
                if (correoPruebas.Length > 0)
                {
                    asunto = $"[PRUEBA - para {factura.Email}] {asunto}";
                    destinatario = correoPruebas;
                }

                await CorreoGraph.EnviarAsync(factura.Empresa, destinatario, asunto, cuerpo, adjuntos);

                Datos.Registrar(factura, "ENVIADO", null);
            }
            catch (Exception ex)
            {
                try
                {
                    Datos.Registrar(factura, "ERROR", ex.Message);
                }
                catch (Exception exRegistro)
                {
                    EventLog.WriteEntry(
                        $"No se pudo registrar el error del documento {factura.IdFacturacionDte} (factura {factura.IdFactura}): {exRegistro.Message}",
                        EventLogEntryType.Error);
                }
            }
        }

        /// <summary>
        /// Nombre del archivo sin extensión, igual que lo guarda el servicio de certificación:
        /// V = {numero_control}, A = {numero_control}_ANULACION, R = {numero_control}_RETORNO
        /// (A y R usan el número de control de la factura original).
        /// </summary>
        private static string NombreArchivo(FacturaPendiente factura)
        {
            if (factura.TipoR == "V")
                return factura.NumeroControl;

            var original = string.IsNullOrWhiteSpace(factura.NumeroControlOriginal)
                ? factura.NumeroControl : factura.NumeroControlOriginal;

            return original + (factura.TipoR == "A" ? "_ANULACION" : "_RETORNO");
        }

        // Las carpetas de mes en el servidor usan el nombre en español y mayúsculas (ENERO, FEBRERO, ...).
        private static readonly string[] MesesEs =
        {
            "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO",
            "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"
        };

        /// <summary>
        /// Busca el PDF y JSON en {RutaArchivos}\{sucursal}\{año}\{MES}\{nombre}.
        /// La anulación y el retorno se guardan en la carpeta del mes de la factura original, por eso
        /// se prueba primero la fecha de la factura y luego la de certificación. Devuelve null si no
        /// están los DOS archivos (nunca se envía un correo incompleto).
        /// </summary>
        private List<string> BuscarArchivos(FacturaPendiente factura)
        {
            var raiz = ConfigurationManager.AppSettings["RutaArchivos"];
            var nombre = NombreArchivo(factura);

            foreach (var fecha in new[] { factura.FechaFactura, factura.FechaCertificacion })
            {
                var meses = new[]
                {
                    MesesEs[fecha.Month - 1],
                    fecha.Month == 9 ? "SETIEMBRE" : null,
                    fecha.ToString("MM"),
                    fecha.Month.ToString(CultureInfo.InvariantCulture)
                };

                foreach (var mes in meses)
                {
                    if (mes == null) continue;

                    var carpeta = Path.Combine(raiz, factura.Sucursal, fecha.Year.ToString(), mes);
                    var pdf = Path.Combine(carpeta, nombre + ".pdf");
                    var json = Path.Combine(carpeta, nombre + ".json");

                    if (File.Exists(pdf) && File.Exists(json))
                        return new List<string> { pdf, json };
                }
            }

            return null;
        }

        private static string NombreTipoDocumento(string idTipoDocumento)
        {
            // En EVA facturacion.idtipo_documento guarda la sigla (FAC, CCF, ...); también se aceptan los códigos de Hacienda.
            switch ((idTipoDocumento ?? "").Trim().ToUpper())
            {
                case "FAC": return "Factura Electrónica";
                case "CCF": return "Comprobante de Crédito Fiscal Electrónico";
                case "NCR": return "Nota de Crédito Electrónica";
                case "NDB": return "Nota de Débito Electrónica";
                case "NRE": return "Nota de Remisión Electrónica";
                case "FSE": return "Factura de Sujeto Excluido Electrónica";
                case "FEX": return "Factura de Exportación Electrónica";
            }
            switch ((idTipoDocumento ?? "").Trim().PadLeft(2, '0'))
            {
                case "01": return "Factura Electrónica";
                case "03": return "Comprobante de Crédito Fiscal Electrónico";
                case "04": return "Nota de Remisión Electrónica";
                case "05": return "Nota de Crédito Electrónica";
                case "06": return "Nota de Débito Electrónica";
                case "07": return "Comprobante de Retención Electrónico";
                case "08": return "Comprobante de Liquidación Electrónico";
                case "11": return "Factura de Exportación Electrónica";
                case "14": return "Factura de Sujeto Excluido Electrónica";
                case "15": return "Comprobante de Donación Electrónico";
                default: return "Documento Tributario Electrónico";
            }
        }

        /// <summary>
        /// Tipo de transmisión según el JSON de la factura (identificacion.tipoOperacion: 1 normal, 2 contingencia).
        /// Devuelve null si no se puede leer, y entonces la fila no se muestra.
        /// </summary>
        private static string LeerTipoTransmision(string rutaJson)
        {
            try
            {
                var json = JObject.Parse(File.ReadAllText(rutaJson));
                var tipoOperacion = (string)json["identificacion"]?["tipoOperacion"];
                if (tipoOperacion == "1") return "Normal";
                if (tipoOperacion == "2") return "Contingencia";
            }
            catch
            {
                // El correo se envía igual; solo se omite el dato
            }
            return null;
        }

        private static string ConstruirAsunto(FacturaPendiente factura)
        {
            var nc = factura.TipoR == "V" ? factura.NumeroControl : (factura.NumeroControlOriginal ?? factura.NumeroControl);
            switch (factura.TipoR)
            {
                case "A": return $"{factura.Empresa} - Anulación de {nc}";
                case "R": return $"{factura.Empresa} - Evento de Retorno de {nc}";
                default: return $"{factura.Empresa} - {nc}";
            }
        }

        private static string Fila(string etiqueta, string valor)
        {
            return $@"
        <tr><td style='padding: 4px 16px 4px 8px; color: #1f6fb2;'>{etiqueta}:</td>
            <td style='padding: 4px 8px;'>{WebUtility.HtmlEncode(valor ?? "")}</td></tr>";
        }

        private string ConstruirCuerpo(FacturaPendiente factura, List<string> adjuntos)
        {
            var nombre = NombreArchivo(factura);
            var tipoDocumento = NombreTipoDocumento(factura.IdTipoDocumento);
            var ncOriginal = factura.NumeroControlOriginal ?? factura.NumeroControl;

            string titulo, introduccion, filas;
            switch (factura.TipoR)
            {
                case "A":
                    titulo = "Invalidación de Documento Tributario Electrónico";
                    introduccion = "Le informamos que el siguiente documento tributario electrónico fue <strong>invalidado (anulado)</strong> " +
                                   "ante el Ministerio de Hacienda. Este correo contiene adjuntos los documentos de la invalidación:";
                    filas = Fila("Documento anulado", tipoDocumento)
                          + Fila("No Control", ncOriginal)
                          + Fila("Fecha del documento", factura.FechaFactura.ToString("dd/MM/yyyy HH:mm"))
                          + Fila("Total del documento anulado", factura.Total.ToString("N2") + " Dólares")
                          + Fila("Código de generación de la invalidación", factura.CodigoGeneracion)
                          + Fila("Sello de Recepción", factura.SelloRecepcion)
                          + Fila("Fecha de invalidación", factura.FechaCertificacion.ToString("dd/MM/yyyy HH:mm"));
                    break;

                case "R":
                    titulo = "Evento de Retorno de Documento Tributario Electrónico";
                    introduccion = "Le informamos que se registró un <strong>evento de retorno</strong> ante el Ministerio de Hacienda " +
                                   "sobre el siguiente documento tributario electrónico. Este correo contiene adjuntos los documentos del evento:";
                    filas = Fila("Documento", tipoDocumento)
                          + Fila("No Control", ncOriginal)
                          + Fila("Fecha del documento", factura.FechaFactura.ToString("dd/MM/yyyy HH:mm"))
                          + Fila("Código de generación del evento", factura.CodigoGeneracion)
                          + Fila("Sello de Recepción", factura.SelloRecepcion)
                          + Fila("Fecha del evento", factura.FechaCertificacion.ToString("dd/MM/yyyy HH:mm"));
                    break;

                default: // V
                    titulo = "Documento Tributario Electrónico";
                    introduccion = "Conforme a la normativa de documentos tributarios electrónicos de El Salvador este correo contiene adjuntos los documentos:";
                    var transmision = LeerTipoTransmision(adjuntos.Find(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase)));
                    filas = Fila("Tipo documento", tipoDocumento)
                          + Fila("No Control", factura.NumeroControl)
                          + Fila("Fecha generación", factura.FechaFactura.ToString("dd/MM/yyyy HH:mm"))
                          + Fila("Código de generación", factura.CodigoGeneracion)
                          + Fila("Sello de Recepción", factura.SelloRecepcion)
                          + (transmision != null ? Fila("Tipo de transmisión", transmision) : "")
                          + Fila("Total del documento", factura.Total.ToString("N2") + " Dólares");
                    break;
            }

            return $@"
<html>
<body style='font-family: Segoe UI, Arial, sans-serif; color: #333; font-size: 14px;'>
    <h2 style='color: #1f6fb2; margin-bottom: 16px;'>{titulo}</h2>
    <p style='margin: 4px 0;'>Estimado Cliente: <strong>{WebUtility.HtmlEncode(factura.NombreCliente ?? "")}</strong></p>
    <p style='margin: 4px 0;'>{introduccion}</p>
    <ul style='margin: 12px 0;'>
        <li>Representación Gráfica: <strong>{WebUtility.HtmlEncode(nombre)}.pdf</strong></li>
        <li>Documento Tributario Electrónico: <strong>{WebUtility.HtmlEncode(nombre)}.json</strong></li>
    </ul>
    <table style='border-collapse: collapse; margin: 16px 0; background-color: #f5f8fa; padding: 10px;'>{filas}
    </table>
    <p style='color: #2e7d32; margin-top: 16px;'>Gracias por su preferencia.</p>
</body>
</html>";
        }
    }
}
