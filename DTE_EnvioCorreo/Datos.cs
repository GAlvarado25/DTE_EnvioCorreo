using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using MySql.Data.MySqlClient;

namespace DTE_EnvioCorreo
{
    public class FacturaPendiente
    {
        /// <summary>Solo para reenvíos pedidos desde EVA (facturacion_correos_reenvio).</summary>
        public int? IdReenvio { get; set; }
        public int IdFacturacionDte { get; set; }
        public int IdFactura { get; set; }
        /// <summary>V = factura DTE, A = anulación, R = evento de retorno</summary>
        public string TipoR { get; set; }
        public string NumeroControl { get; set; }
        /// <summary>Número de control de la factura (V); los archivos de A y R lo usan con sufijo.</summary>
        public string NumeroControlOriginal { get; set; }
        public string CodigoGeneracion { get; set; }
        public string SelloRecepcion { get; set; }
        public DateTime FechaCertificacion { get; set; }
        public DateTime FechaFactura { get; set; }
        public string IdTipoDocumento { get; set; }
        public string Documento { get; set; }
        public double Total { get; set; }
        public string Empresa { get; set; }
        public string Sucursal { get; set; }
        public string Email { get; set; }
        public string NombreCliente { get; set; }
    }

    public static class Datos
    {
        private static string CadenaConexion =>
            ConfigurationManager.ConnectionStrings["EVA"].ConnectionString;

        public static List<FacturaPendiente> ObtenerPendientes(int maxIntentos, DateTime fechaInicio)
        {
            using (var conexion = new MySqlConnection(CadenaConexion))
            using (var comando = new MySqlCommand("DTE_Consulta_Correos_Pendientes", conexion))
            {
                comando.CommandType = CommandType.StoredProcedure;
                comando.Parameters.AddWithValue("p_max_intentos", maxIntentos);
                comando.Parameters.AddWithValue("p_fecha_inicio", fechaInicio);

                conexion.Open();
                return Leer(comando, false);
            }
        }

        /// <summary>Solicitudes del botón "Reenviar Correo" de EVA pendientes de enviar.</summary>
        public static List<FacturaPendiente> ObtenerReenvios(int maxIntentos)
        {
            using (var conexion = new MySqlConnection(CadenaConexion))
            using (var comando = new MySqlCommand("DTE_Consulta_Reenvios_Pendientes", conexion))
            {
                comando.CommandType = CommandType.StoredProcedure;
                comando.Parameters.AddWithValue("p_max_intentos", maxIntentos);

                conexion.Open();
                return Leer(comando, true);
            }
        }

        private static List<FacturaPendiente> Leer(MySqlCommand comando, bool esReenvio)
        {
            var lista = new List<FacturaPendiente>();
            using (var lector = comando.ExecuteReader())
            {
                while (lector.Read())
                {
                    lista.Add(new FacturaPendiente
                    {
                        IdReenvio = esReenvio ? (int?)lector.GetInt32("idreenvio") : null,
                        IdFacturacionDte = lector.GetInt32("idfacturacion_dte"),
                        IdFactura = lector.GetInt32("idfactura"),
                        TipoR = (Convert.ToString(lector["tipo_r"]) ?? "").Trim().ToUpper(),
                        NumeroControl = lector["numero_control"] as string,
                        NumeroControlOriginal = lector["numero_control_original"] as string,
                        CodigoGeneracion = lector["codigo_generacion"] as string,
                        SelloRecepcion = lector["sello_recepcion"] as string,
                        FechaCertificacion = lector.GetDateTime("fecha_certificacion"),
                        FechaFactura = lector.GetDateTime("fecha_factura"),
                        IdTipoDocumento = lector["idtipo_documento"] as string,
                        Documento = lector["documento"] as string,
                        Total = Convert.ToDouble(lector["total"]),
                        Empresa = lector["empresa"] as string,
                        Sucursal = lector["sucursal"] as string,
                        Email = lector["email"] as string,
                        NombreCliente = lector["nombre_cliente"] as string
                    });
                }
            }
            return lista;
        }

        /// <summary>Registra el resultado: en la cola de reenvíos si viene de EVA, si no en facturacion_correos.</summary>
        public static void Registrar(FacturaPendiente factura, string estado, string error)
        {
            if (factura.IdReenvio.HasValue)
                RegistrarReenvio(factura.IdReenvio.Value, estado, error);
            else
                RegistrarCorreo(factura, factura.Email, estado, error);
        }

        private static object Recortar(string error) =>
            error == null ? (object)DBNull.Value : (error.Length > 500 ? error.Substring(0, 500) : error);

        public static void RegistrarReenvio(int idReenvio, string estado, string error)
        {
            using (var conexion = new MySqlConnection(CadenaConexion))
            using (var comando = new MySqlCommand("DTE_Registra_Reenvio", conexion))
            {
                comando.CommandType = CommandType.StoredProcedure;
                comando.Parameters.AddWithValue("p_idreenvio", idReenvio);
                comando.Parameters.AddWithValue("p_estado", estado);
                comando.Parameters.AddWithValue("p_error", Recortar(error));

                conexion.Open();
                comando.ExecuteNonQuery();
            }
        }

        public static void RegistrarCorreo(FacturaPendiente factura, string destinatario, string estado, string error)
        {
            using (var conexion = new MySqlConnection(CadenaConexion))
            using (var comando = new MySqlCommand("DTE_Registra_Correo", conexion))
            {
                comando.CommandType = CommandType.StoredProcedure;
                comando.Parameters.AddWithValue("p_idfacturacion_dte", factura.IdFacturacionDte);
                comando.Parameters.AddWithValue("p_idfactura", factura.IdFactura);
                comando.Parameters.AddWithValue("p_tipo_r", factura.TipoR);
                comando.Parameters.AddWithValue("p_destinatario", (object)destinatario ?? DBNull.Value);
                comando.Parameters.AddWithValue("p_estado", estado);
                comando.Parameters.AddWithValue("p_error", Recortar(error));

                conexion.Open();
                comando.ExecuteNonQuery();
            }
        }
    }
}
