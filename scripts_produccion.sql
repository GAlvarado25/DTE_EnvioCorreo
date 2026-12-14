-- =====================================================================
-- DTE_EnvioCorreo - Paso a producción (megabase_main)
-- Ejecutar a mano, en orden. Cada bloque es independiente.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1) VERIFICACIÓN (solo lectura): que los objetos sean de la versión actual
-- ---------------------------------------------------------------------

-- Debe mostrar: idfacturacion_dte, idfactura, tipo_r, destinatario, estado, error,
--               intentos, fecha_registro, fecha_envio
-- Si NO aparecen "intentos" y "fecha_registro": ejecutar scripts_migracion_un_registro.sql
-- (un solo registro por documento que se actualiza en cada intento) y volver a verificar.
SHOW COLUMNS FROM facturacion_correos;

-- Debe existir la cola de reenvíos (botón "Reenviar Correo" de EVA)
SHOW COLUMNS FROM facturacion_correos_reenvio;

-- Los 5 procedimientos.
--   DTE_Consulta_Correos_Pendientes: ok_sin_correo = 1 y ok_por_documento = 1
--   DTE_Registra_Correo:             ok_un_registro = 1
SELECT routine_name,
       routine_definition LIKE '%HAVING email IS NOT NULL%'  AS ok_sin_correo,
       routine_definition LIKE '%idfacturacion_dte%'         AS ok_por_documento,
       routine_definition LIKE '%ON DUPLICATE KEY UPDATE%'   AS ok_un_registro
FROM information_schema.routines
WHERE routine_schema = DATABASE()
  AND routine_name IN ('DTE_Consulta_Correos_Pendientes', 'DTE_Registra_Correo',
                       'DTE_Solicita_Reenvio_Correo', 'DTE_Consulta_Reenvios_Pendientes',
                       'DTE_Registra_Reenvio');
-- Si falta alguno o DTE_Consulta_Correos_Pendientes sale con ok_sin_correo = 0:
-- volver a crear los procedimientos con scripts_bd.sql (solo la parte DELIMITER $$ ... DELIMITER ;,
-- precedida de DROP PROCEDURE IF EXISTS <nombre>; por cada uno).


-- ---------------------------------------------------------------------
-- 2) LIMPIEZA DE LA PRUEBA
-- Durante la prueba los correos llegaron a galvarado@... pero quedaron registrados como
-- ENVIADO con el correo del cliente. Si no se borran, a esos clientes nunca se les envía.
-- Ajustar las fechas: inicio de la prueba y momento en que se detuvo el servicio de prueba.
-- ---------------------------------------------------------------------

SET @inicio_prueba = '2026-12-14 11:00:00';
SET @fin_prueba    = '2026-12-14 23:59:59';   -- <-- AJUSTAR a la hora en que se detuvo la prueba

-- Revisar primero qué se va a borrar
SELECT * FROM facturacion_correos
WHERE fecha_envio BETWEEN @inicio_prueba AND @fin_prueba;

SELECT * FROM facturacion_correos_reenvio
WHERE fecha_solicitud BETWEEN @inicio_prueba AND @fin_prueba;

-- Si lo anterior es correcto, borrar
DELETE FROM facturacion_correos
WHERE fecha_envio BETWEEN @inicio_prueba AND @fin_prueba;

DELETE FROM facturacion_correos_reenvio
WHERE fecha_solicitud BETWEEN @inicio_prueba AND @fin_prueba;
