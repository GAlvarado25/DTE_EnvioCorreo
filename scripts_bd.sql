-- =====================================================================
-- DTE_EnvioCorreo - Script de base de datos
-- Tabla de control de correos enviados + procedimientos.
-- Ejecutar completo (crea las 2 tablas y los 5 procedimientos).
-- =====================================================================

-- UN registro por documento de facturacion_dte; cada intento actualiza el mismo registro.
--   tipo_r V = factura DTE, A = anulación (invalidación), R = evento de retorno
CREATE TABLE facturacion_correos (
    idfacturacion_correos INT AUTO_INCREMENT PRIMARY KEY,
    idfacturacion_dte INT NOT NULL,
    idfactura INT NOT NULL,
    tipo_r CHAR(1) NOT NULL,
    destinatario VARCHAR(200) NULL,
    estado VARCHAR(15) NOT NULL, -- ENVIADO | ERROR | SIN_ARCHIVO (resultado del último intento)
    error VARCHAR(500) NULL,     -- error del último intento (vacío si se envió)
    intentos INT NOT NULL DEFAULT 1,
    fecha_registro DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP, -- primer intento
    fecha_envio DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,    -- último intento (o fecha de envío si ENVIADO)
    UNIQUE INDEX uq_correos_dte (idfacturacion_dte),
    INDEX idx_correos_factura (idfactura),
    INDEX idx_correos_estado (estado)
);

-- Cola de reenvíos que pide EVA con el botón "Reenviar Correo" (correo equivocado u otro destinatario).
-- EVA solo inserta la solicitud; el servicio la procesa y manda el PDF y JSON adjuntos.
CREATE TABLE facturacion_correos_reenvio (
    idreenvio INT AUTO_INCREMENT PRIMARY KEY,
    idfactura INT NOT NULL,
    tipo_r CHAR(1) NOT NULL,              -- V factura, A anulación, R evento de retorno
    destinatario VARCHAR(200) NOT NULL,
    idusuario INT NULL,
    equipo VARCHAR(100) NULL,
    fecha_solicitud DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    estado VARCHAR(15) NOT NULL DEFAULT 'PENDIENTE', -- PENDIENTE | ENVIADO | ERROR | SIN_ARCHIVO
    intentos INT NOT NULL DEFAULT 0,
    error VARCHAR(500) NULL,
    fecha_envio DATETIME NULL,
    INDEX idx_reenvio_estado (estado),
    INDEX idx_reenvio_factura (idfactura)
);

DELIMITER $$

-- Documentos certificados (V, A, R) sin correo ENVIADO y con menos de p_max_intentos intentos.
-- Para A y R los archivos llevan el número de control de la factura original + sufijo
-- (_ANULACION / _RETORNO) y se guardan en la carpeta del mes de la factura original.
CREATE PROCEDURE DTE_Consulta_Correos_Pendientes(
    IN p_max_intentos INT,
    IN p_fecha_inicio DATETIME
)
BEGIN
    SELECT
        d.idfacturacion_dte,
        d.idfactura,
        d.tipo_r,
        d.numero_control,
        COALESCE(
            (SELECT v.numero_control FROM facturacion_dte v
              WHERE v.idfactura = d.idfactura AND v.tipo_r = 'V'
              ORDER BY v.idfacturacion_dte DESC LIMIT 1),
            d.numero_control)  AS numero_control_original,
        d.codigo_generacion,
        d.sello_recepcion,
        d.fecha_certificacion,
        f.fecha            AS fecha_factura,
        f.idtipo_documento,
        f.documento,
        f.total,
        f.idempresa,
        e.Descripcion      AS empresa,
        pv.descripcion     AS sucursal,
        COALESCE(NULLIF(TRIM(cx.email), ''), NULLIF(TRIM(c.email), '')) AS email,
        COALESCE(NULLIF(TRIM(cx.nombre), ''), c.nombre)                 AS nombre_cliente
    FROM facturacion_dte d
    INNER JOIN facturacion f        ON f.idfacturacion = d.idfactura
    INNER JOIN puntos_venta pv      ON pv.idpuntos_venta = f.idpunto_venta
    INNER JOIN empresas e           ON e.idEmpresa = f.idempresa
    LEFT  JOIN facturacion_clientex cx ON cx.idfactura = d.idfactura
    LEFT  JOIN facturacion_cliente fc  ON fc.idfactura = d.idfactura
    LEFT  JOIN clientes c              ON c.idcliente = fc.idcliente
    WHERE d.enviada = 1
      AND d.tipo_r IN ('V', 'A', 'R')
      AND NULLIF(TRIM(d.sello_recepcion), '') IS NOT NULL
      AND d.fecha_certificacion >= p_fecha_inicio
      AND NOT EXISTS (
            SELECT 1 FROM facturacion_correos co
            WHERE co.idfacturacion_dte = d.idfacturacion_dte
              AND (co.estado = 'ENVIADO' OR co.intentos >= p_max_intentos))
    HAVING email IS NOT NULL   -- sin correo del cliente no se intenta ni se registra nada
    ORDER BY d.fecha_certificacion;
END$$

CREATE PROCEDURE DTE_Registra_Correo(
    IN p_idfacturacion_dte INT,
    IN p_idfactura INT,
    IN p_tipo_r CHAR(1),
    IN p_destinatario VARCHAR(200),
    IN p_estado VARCHAR(15),
    IN p_error VARCHAR(500)
)
BEGIN
    -- Primer intento: inserta. Siguientes: actualiza el mismo registro y suma el intento.
    INSERT INTO facturacion_correos (idfacturacion_dte, idfactura, tipo_r, destinatario, estado, error)
    VALUES (p_idfacturacion_dte, p_idfactura, p_tipo_r, p_destinatario, p_estado, p_error)
    ON DUPLICATE KEY UPDATE
        destinatario = VALUES(destinatario),
        estado       = VALUES(estado),
        error        = VALUES(error),
        intentos     = intentos + 1,
        fecha_envio  = NOW();
END$$

-- Lo llama EVA desde el botón "Reenviar Correo".
CREATE PROCEDURE DTE_Solicita_Reenvio_Correo(
    IN p_idfactura INT,
    IN p_tipo_r CHAR(1),
    IN p_destinatario VARCHAR(200),
    IN p_idusuario INT,
    IN p_equipo VARCHAR(100)
)
BEGIN
    INSERT INTO facturacion_correos_reenvio (idfactura, tipo_r, destinatario, idusuario, equipo)
    VALUES (p_idfactura, p_tipo_r, TRIM(p_destinatario), p_idusuario, p_equipo);
END$$

-- Reenvíos pendientes con los datos del documento certificado (última fila de facturacion_dte de ese tipo).
-- Si el documento aún no está certificado, la solicitud espera hasta que lo esté.
CREATE PROCEDURE DTE_Consulta_Reenvios_Pendientes(
    IN p_max_intentos INT
)
BEGIN
    SELECT
        r.idreenvio,
        d.idfacturacion_dte,
        d.idfactura,
        d.tipo_r,
        d.numero_control,
        COALESCE(
            (SELECT v.numero_control FROM facturacion_dte v
              WHERE v.idfactura = d.idfactura AND v.tipo_r = 'V'
              ORDER BY v.idfacturacion_dte DESC LIMIT 1),
            d.numero_control)  AS numero_control_original,
        d.codigo_generacion,
        d.sello_recepcion,
        d.fecha_certificacion,
        f.fecha            AS fecha_factura,
        f.idtipo_documento,
        f.documento,
        f.total,
        f.idempresa,
        e.Descripcion      AS empresa,
        pv.descripcion     AS sucursal,
        r.destinatario     AS email,
        COALESCE(NULLIF(TRIM(cx.nombre), ''), c.nombre) AS nombre_cliente
    FROM facturacion_correos_reenvio r
    INNER JOIN facturacion_dte d ON d.idfacturacion_dte = (
            SELECT d2.idfacturacion_dte FROM facturacion_dte d2
            WHERE d2.idfactura = r.idfactura AND d2.tipo_r = r.tipo_r
              AND d2.enviada = 1 AND NULLIF(TRIM(d2.sello_recepcion), '') IS NOT NULL
            ORDER BY d2.idfacturacion_dte DESC LIMIT 1)
    INNER JOIN facturacion f        ON f.idfacturacion = d.idfactura
    INNER JOIN puntos_venta pv      ON pv.idpuntos_venta = f.idpunto_venta
    INNER JOIN empresas e           ON e.idEmpresa = f.idempresa
    LEFT  JOIN facturacion_clientex cx ON cx.idfactura = d.idfactura
    LEFT  JOIN facturacion_cliente fc  ON fc.idfactura = d.idfactura
    LEFT  JOIN clientes c              ON c.idcliente = fc.idcliente
    WHERE r.estado <> 'ENVIADO'
      AND r.intentos < p_max_intentos
    ORDER BY r.idreenvio;
END$$

CREATE PROCEDURE DTE_Registra_Reenvio(
    IN p_idreenvio INT,
    IN p_estado VARCHAR(15),
    IN p_error VARCHAR(500)
)
BEGIN
    UPDATE facturacion_correos_reenvio
    SET estado = p_estado,
        error = p_error,
        intentos = intentos + 1,
        fecha_envio = IF(p_estado = 'ENVIADO', NOW(), fecha_envio)
    WHERE idreenvio = p_idreenvio;
END$$

DELIMITER ;
