-- =====================================================================
-- DTE_EnvioCorreo - Migración: UN registro por documento en facturacion_correos
-- Antes: una fila por intento. Ahora: una fila por documento (idfacturacion_dte)
-- que se actualiza en cada intento y lleva el contador "intentos".
-- Para bases donde facturacion_correos ya existe. Ejecutar completo, una sola vez.
-- No requiere recompilar ni reinstalar el servicio (mismos parámetros).
-- =====================================================================

-- 1) Columnas nuevas
ALTER TABLE facturacion_correos
    ADD COLUMN intentos INT NOT NULL DEFAULT 1 AFTER error,
    ADD COLUMN fecha_registro DATETIME NULL AFTER intentos;

-- 2) Consolidar: el registro más reciente de cada documento se queda con el total de intentos
--    y la fecha del primer intento
UPDATE facturacion_correos co
INNER JOIN (
    SELECT idfacturacion_dte,
           MAX(idfacturacion_correos) AS ultimo,
           COUNT(*)                   AS total,
           MIN(fecha_envio)           AS primero
    FROM facturacion_correos
    GROUP BY idfacturacion_dte
) x ON x.ultimo = co.idfacturacion_correos
SET co.intentos = x.total,
    co.fecha_registro = x.primero;

-- 3) Borrar los registros anteriores de cada documento (ya quedaron sumados en el último)
DELETE co FROM facturacion_correos co
INNER JOIN (
    SELECT idfacturacion_dte, MAX(idfacturacion_correos) AS ultimo
    FROM facturacion_correos
    GROUP BY idfacturacion_dte
) x ON x.idfacturacion_dte = co.idfacturacion_dte
WHERE co.idfacturacion_correos < x.ultimo;

-- 4) Un solo registro por documento
ALTER TABLE facturacion_correos
    MODIFY fecha_registro DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    DROP INDEX idx_correos_dte,
    ADD UNIQUE INDEX uq_correos_dte (idfacturacion_dte);

-- 5) Procedimientos
DROP PROCEDURE IF EXISTS DTE_Consulta_Correos_Pendientes;
DROP PROCEDURE IF EXISTS DTE_Registra_Correo;

DELIMITER $$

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

DELIMITER ;
