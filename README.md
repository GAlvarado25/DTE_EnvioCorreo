# DTE_EnvioCorreo

Servicio de Windows (.NET Framework 4.7.2) que envía por correo a los clientes los DTE certificados de El Salvador con el **PDF y JSON adjuntos**, usando Microsoft Graph. Reemplaza el correo con links de EVA, así ya no hace falta guardar los archivos en AWS.

## Qué envía

Lee `facturacion_dte` (base `megabase_main`) y envía los documentos certificados (`enviada = 1`, con sello) desde `FechaInicio`:

| tipo_r | Correo | Adjuntos |
|---|---|---|
| V | Factura DTE | `{numero_control}.pdf/.json` |
| A | Anulación (invalidación) | `{numero_control}_ANULACION.pdf/.json` |
| R | Evento de retorno | `{numero_control}_RETORNO.pdf/.json` |

Los archivos se buscan en `RutaArchivos\{sucursal}\{año}\{MES}\` (A y R en la carpeta del mes de la factura original). Clientes sin correo no se intentan ni se registran.

El botón **Reenviar Correo** de EVA deja una solicitud en `facturacion_correos_reenvio` y este servicio la envía al correo indicado.

## Configuración

`App.config` no está en el repositorio porque tiene contraseñas. Copiar `DTE_EnvioCorreo/App.config.example` a `DTE_EnvioCorreo/App.config` y completar:

- Conexión `EVA` (usuario y contraseña de MySQL)
- `GraphClientId`, `GraphClientSecret`, `GraphTenantId`
- `FechaInicio`: solo envía documentos certificados desde esta fecha
- `CorreoPruebas`: si tiene valor, todo se envía ahí (nunca al cliente). En producción, vacío.

## Base de datos

- `scripts_bd.sql`: instalación nueva (2 tablas y 5 procedimientos).
- `scripts_migracion_un_registro.sql`: para tablas existentes, deja un registro por documento con contador de intentos.
- `scripts_produccion.sql`: verificación y limpieza al pasar a producción.

## Compilar e instalar

Compilar en Release con Visual Studio 2022 / MSBuild. La guía completa de instalación está en [PASOS_PRODUCCION.md](PASOS_PRODUCCION.md).

**Importante:** la cuenta con la que corre el servicio debe tener acceso de lectura a la carpeta `RutaArchivos` (`\\ena\...`). Si no lo tiene, el servicio no envía nada y lo registra en el Visor de eventos.
