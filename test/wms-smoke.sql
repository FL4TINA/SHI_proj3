-- wms 스키마 동작 확인. 넣은 데이터는 ROLLBACK으로 지운다.
-- 실행: docker compose exec -T mysql sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" mysql -u"$MYSQL_USER" wms' < test/wms-smoke.sql
USE wms;
START TRANSACTION;

INSERT INTO warehouse (code, name) VALUES ('SMOKE', '확인용 창고');
SET @w = LAST_INSERT_ID();
INSERT INTO zone (warehouse_id, code, name) VALUES (@w, 'A', '보관 A');
SET @z = LAST_INSERT_ID();
INSERT INTO location (zone_id, code, width_cm, depth_cm, height_cm) VALUES (@z, 'A-01-01-01', 100, 100, 100);
SET @l = LAST_INSERT_ID();
INSERT INTO item (code, name, width_cm, depth_cm, height_cm, weight_kg) VALUES ('SMOKE-BOX', '확인용 상자', 10, 10, 10, 2.5);
SET @i = LAST_INSERT_ID();

SELECT IF(free_cm3 = 1000000, 'PASS', 'FAIL') AS result, '빈 칸의 남은 공간은 칸 부피' AS check_name
FROM v_location_usage WHERE location_id = @l;

INSERT INTO inventory (location_id, item_id, quantity) VALUES (@l, @i, 5);

SELECT IF(free_cm3 = 995000 AND used_weight_kg = 12.5, 'PASS', 'FAIL') AS result, '상자 5개를 넣은 뒤 남은 공간과 무게' AS check_name
FROM v_location_usage WHERE location_id = @l;

ROLLBACK;
