# DTE_EnvioCorreo — Paso a producción

Envía al cliente el PDF y el JSON **adjuntos** (factura V, anulación A, evento de retorno R) y reemplaza el correo con links de EVA. Con esto ya no hace falta subir los archivos a AWS.

Paquete listo: `Despliegue\DTE_EnvioCorreo\` (Release, configurado para `megabase_main`, `CorreoPruebas` vacío).

---

## 1. Base de datos (megabase_main)

Ejecutar `scripts_produccion.sql`:

1. **Verificación** (bloque 1, solo lectura): las tablas y los 5 procedimientos deben ser de la versión actual. Si alguno falta o sale `ok_* = 0`, recrearlo con `scripts_bd.sql`.
   - Si `facturacion_correos` no tiene las columnas `intentos` y `fecha_registro`, ejecutar **`scripts_migracion_un_registro.sql`** (una vez). Deja un solo registro por documento que se actualiza en cada intento, juntando los que ya existan. No hay que recompilar el servicio.
2. **Limpieza de la prueba** (bloque 2): detener antes el servicio de prueba, ajustar `@fin_prueba`, revisar con los `SELECT` y luego borrar.

## 2. Publicar EVA (rama `galvarado` de Gaby-SV2)

Cambios:
- Se quitó el correo con links en Facturación, Devoluciones y Reversión FSE.
- El botón **Reenviar Correo** ya no envía: registra la solicitud en `facturacion_correos_reenvio` y el servicio la manda con adjuntos al correo escrito en pantalla.

Anotar la **hora exacta** de la publicación: es la `FechaInicio` del paso 3.
Las cajas que sigan con la versión anterior abierta mandarán todavía el correo con links hasta que actualicen.

## 3. Instalar el servicio

1. En `Despliegue\DTE_EnvioCorreo\DTE_EnvioCorreo.exe.config`, poner `FechaInicio` = hora de publicación de EVA (formato `yyyy-MM-dd HH:mm`).
   Los documentos anteriores ya recibieron el correo con links y no se vuelven a enviar.
2. Copiar la carpeta al servidor de servicios (donde corren `DTE_SVService` y `UploadFilesService`).
3. Si el servicio de prueba ya está instalado ahí: detenerlo, reemplazar los archivos y arrancarlo. Si no, instalar (consola como administrador):

   ```powershell
   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\InstallUtil.exe "C:\Servicios\DTE_EnvioCorreo\DTE_EnvioCorreo.exe"
   ```
   ```powershell
   Start-Service DTE_EnvioCorreo
   ```

   Corre como **LocalSystem** (igual que UploadFilesService, que ya tiene acceso a `\\ena\...\FEL-SV`) y arranca automático con Windows.

## 4. Comprobar

- Certificar una factura con cliente que tenga correo: debe llegar en menos de 1 minuto después de que el PDF/JSON estén en la carpeta.
- Revisar resultados:
  ```sql
  SELECT estado, COUNT(*) FROM facturacion_correos WHERE fecha_envio >= CURDATE() GROUP BY estado;
  SELECT * FROM facturacion_correos WHERE estado <> 'ENVIADO' ORDER BY fecha_envio DESC LIMIT 20;
  ```
- Errores generales del servicio: Visor de eventos → Registros de Windows → Aplicación, origen `DTE_EnvioCorreo`.

Un registro por documento: cada intento actualiza `estado`, `error`, `fecha_envio` y suma `intentos` (`fecha_registro` = primer intento).
Estados: `ENVIADO`, `ERROR` (falló Graph; reintenta), `SIN_ARCHIVO` (a los 30 min no estaban PDF y JSON). Se deja de intentar al llegar a 5 intentos (`MaxIntentos`). Clientes sin correo no se registran.
Para que un documento vuelva a intentarse: `UPDATE facturacion_correos SET intentos = 0 WHERE idfacturacion_dte = ...;`

## 5. Después (dejar de usar AWS)

- Cuando el servicio lleve unos días bien: detener y deshabilitar `UploadFilesService`.
  ```powershell
  Stop-Service UploadFilesService
  ```
  ```powershell
  Set-Service UploadFilesService -StartupType Disabled
  ```
- Desactivar en AWS las claves que están escritas en `UploadFilesService.cs`.
- Los correos viejos tienen links a `felsv.mega-autoparts.com`; decidir cuánto tiempo mantener los archivos en S3 (regla de ciclo de vida) antes de borrarlos.

## Volver atrás

`Stop-Service DTE_EnvioCorreo` y publicar la versión anterior de EVA. El servicio no modifica tablas de facturación; solo escribe en `facturacion_correos` y `facturacion_correos_reenvio`.

## Pendiente fuera de este alcance

- `Empresas.json` del servicio de certificación tiene una segunda empresa (`mymbase_main`). Este servicio solo atiende `megabase_main`; para la otra empresa haría falta una segunda instalación con su propia conexión.
