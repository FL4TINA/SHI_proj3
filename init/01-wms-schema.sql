-- WMS(창고관리시스템) 데이터베이스. 여러 번 실행해도 안전하다.
-- 길이는 cm, 무게는 kg.

CREATE DATABASE IF NOT EXISTS wms;
USE wms;

-- ───────── 기준정보 ─────────

CREATE TABLE IF NOT EXISTS warehouse (
  warehouse_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  code         VARCHAR(20)  NOT NULL UNIQUE COMMENT '창고 코드',
  name         VARCHAR(100) NOT NULL,
  address      VARCHAR(255),
  created_at   TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP
) COMMENT = '창고';

CREATE TABLE IF NOT EXISTS zone (
  zone_id      INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  warehouse_id INT UNSIGNED NOT NULL,
  code         VARCHAR(20)  NOT NULL COMMENT '구역 코드',
  name         VARCHAR(100) NOT NULL,
  zone_type    ENUM('STORAGE', 'RECEIVING', 'SHIPPING') NOT NULL DEFAULT 'STORAGE' COMMENT '보관, 입고장, 출고장',
  UNIQUE KEY uq_zone (warehouse_id, code),
  CONSTRAINT fk_zone_warehouse FOREIGN KEY (warehouse_id) REFERENCES warehouse (warehouse_id)
) COMMENT = '구역';

CREATE TABLE IF NOT EXISTS location (
  location_id   INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  zone_id       INT UNSIGNED NOT NULL,
  code          VARCHAR(30) NOT NULL COMMENT '칸 코드. 예: A-01-02-03 (통로-랙-단-칸)',
  aisle         VARCHAR(10) COMMENT '통로',
  rack          VARCHAR(10) COMMENT '랙',
  level_no      VARCHAR(10) COMMENT '단',
  bin_no        VARCHAR(10) COMMENT '칸',
  width_cm      DECIMAL(8, 2) NOT NULL,
  depth_cm      DECIMAL(8, 2) NOT NULL,
  height_cm     DECIMAL(8, 2) NOT NULL,
  max_weight_kg DECIMAL(10, 3) COMMENT '최대 하중. 비워 두면 제한 없음',
  is_active     BOOLEAN NOT NULL DEFAULT TRUE,
  UNIQUE KEY uq_location (zone_id, code),
  CONSTRAINT fk_location_zone FOREIGN KEY (zone_id) REFERENCES zone (zone_id),
  CONSTRAINT ck_location_size CHECK (width_cm > 0 AND depth_cm > 0 AND height_cm > 0)
) COMMENT = '로케이션(선반 칸)';

CREATE TABLE IF NOT EXISTS item (
  item_id    INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  code       VARCHAR(50)  NOT NULL UNIQUE COMMENT '품목 코드(SKU)',
  name       VARCHAR(200) NOT NULL,
  barcode    VARCHAR(50),
  unit       VARCHAR(10) NOT NULL DEFAULT 'EA' COMMENT '수량 단위',
  width_cm   DECIMAL(8, 2) NOT NULL,
  depth_cm   DECIMAL(8, 2) NOT NULL,
  height_cm  DECIMAL(8, 2) NOT NULL,
  weight_kg  DECIMAL(10, 3) NOT NULL DEFAULT 0,
  is_active  BOOLEAN NOT NULL DEFAULT TRUE,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  CONSTRAINT ck_item_size CHECK (width_cm > 0 AND depth_cm > 0 AND height_cm > 0)
) COMMENT = '품목';

CREATE TABLE IF NOT EXISTS partner (
  partner_id   INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  code         VARCHAR(20)  NOT NULL UNIQUE,
  name         VARCHAR(100) NOT NULL,
  partner_type ENUM('SUPPLIER', 'CUSTOMER') NOT NULL COMMENT '공급사, 고객',
  phone        VARCHAR(30),
  address      VARCHAR(255)
) COMMENT = '거래처';

-- ───────── 입고 ─────────

CREATE TABLE IF NOT EXISTS inbound_order (
  inbound_order_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  order_no         VARCHAR(30) NOT NULL UNIQUE COMMENT '입고 번호',
  warehouse_id     INT UNSIGNED NOT NULL,
  partner_id       INT UNSIGNED COMMENT '공급사',
  status           ENUM('PLANNED', 'RECEIVING', 'COMPLETED', 'CANCELLED') NOT NULL DEFAULT 'PLANNED',
  expected_date    DATE COMMENT '입고 예정일',
  created_at       TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  CONSTRAINT fk_inbound_warehouse FOREIGN KEY (warehouse_id) REFERENCES warehouse (warehouse_id),
  CONSTRAINT fk_inbound_partner FOREIGN KEY (partner_id) REFERENCES partner (partner_id)
) COMMENT = '입고 예정';

CREATE TABLE IF NOT EXISTS inbound_order_line (
  inbound_order_line_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  inbound_order_id      INT UNSIGNED NOT NULL,
  line_no               INT UNSIGNED NOT NULL,
  item_id               INT UNSIGNED NOT NULL,
  lot_no                VARCHAR(50) NOT NULL DEFAULT '',
  expected_quantity     INT UNSIGNED NOT NULL,
  received_quantity     INT UNSIGNED NOT NULL DEFAULT 0,
  UNIQUE KEY uq_inbound_line (inbound_order_id, line_no),
  CONSTRAINT fk_inbound_line_order FOREIGN KEY (inbound_order_id) REFERENCES inbound_order (inbound_order_id) ON DELETE CASCADE,
  CONSTRAINT fk_inbound_line_item FOREIGN KEY (item_id) REFERENCES item (item_id)
) COMMENT = '입고 예정 품목';

-- ───────── 출고 ─────────

CREATE TABLE IF NOT EXISTS outbound_order (
  outbound_order_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  order_no          VARCHAR(30) NOT NULL UNIQUE COMMENT '출고 번호',
  warehouse_id      INT UNSIGNED NOT NULL,
  partner_id        INT UNSIGNED COMMENT '고객',
  status            ENUM('PLANNED', 'ALLOCATED', 'PICKING', 'SHIPPED', 'CANCELLED') NOT NULL DEFAULT 'PLANNED',
  requested_date    DATE COMMENT '출고 요청일',
  created_at        TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  CONSTRAINT fk_outbound_warehouse FOREIGN KEY (warehouse_id) REFERENCES warehouse (warehouse_id),
  CONSTRAINT fk_outbound_partner FOREIGN KEY (partner_id) REFERENCES partner (partner_id)
) COMMENT = '출고 주문';

CREATE TABLE IF NOT EXISTS outbound_order_line (
  outbound_order_line_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  outbound_order_id      INT UNSIGNED NOT NULL,
  line_no                INT UNSIGNED NOT NULL,
  item_id                INT UNSIGNED NOT NULL,
  ordered_quantity       INT UNSIGNED NOT NULL,
  allocated_quantity     INT UNSIGNED NOT NULL DEFAULT 0,
  shipped_quantity       INT UNSIGNED NOT NULL DEFAULT 0,
  UNIQUE KEY uq_outbound_line (outbound_order_id, line_no),
  CONSTRAINT fk_outbound_line_order FOREIGN KEY (outbound_order_id) REFERENCES outbound_order (outbound_order_id) ON DELETE CASCADE,
  CONSTRAINT fk_outbound_line_item FOREIGN KEY (item_id) REFERENCES item (item_id)
) COMMENT = '출고 주문 품목';

-- ───────── 재고 ─────────

CREATE TABLE IF NOT EXISTS inventory (
  inventory_id       BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  location_id        INT UNSIGNED NOT NULL,
  item_id            INT UNSIGNED NOT NULL,
  lot_no             VARCHAR(50) NOT NULL DEFAULT '' COMMENT '로트 번호. 로트 관리를 안 하면 빈 문자열',
  quantity           INT NOT NULL COMMENT '보유 수량',
  allocated_quantity INT NOT NULL DEFAULT 0 COMMENT '출고에 할당된 수량',
  updated_at         TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  UNIQUE KEY uq_inventory (location_id, item_id, lot_no),
  CONSTRAINT fk_inventory_location FOREIGN KEY (location_id) REFERENCES location (location_id),
  CONSTRAINT fk_inventory_item FOREIGN KEY (item_id) REFERENCES item (item_id),
  CONSTRAINT ck_inventory_quantity CHECK (quantity >= 0 AND allocated_quantity >= 0 AND allocated_quantity <= quantity)
) COMMENT = '재고(칸 × 품목 × 로트)';

CREATE TABLE IF NOT EXISTS inventory_transaction (
  transaction_id         BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
  transaction_type       ENUM('INBOUND', 'OUTBOUND', 'MOVE', 'ADJUST') NOT NULL COMMENT '입고, 출고, 이동, 조정',
  item_id                INT UNSIGNED NOT NULL,
  lot_no                 VARCHAR(50) NOT NULL DEFAULT '',
  from_location_id       INT UNSIGNED COMMENT '나간 칸. 입고면 비움',
  to_location_id         INT UNSIGNED COMMENT '들어간 칸. 출고면 비움',
  quantity               INT NOT NULL COMMENT '조정은 음수 가능',
  inbound_order_line_id  INT UNSIGNED,
  outbound_order_line_id INT UNSIGNED,
  memo                   VARCHAR(255),
  created_at             TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  KEY ix_transaction_item (item_id, created_at),
  CONSTRAINT fk_transaction_item FOREIGN KEY (item_id) REFERENCES item (item_id),
  CONSTRAINT fk_transaction_from FOREIGN KEY (from_location_id) REFERENCES location (location_id),
  CONSTRAINT fk_transaction_to FOREIGN KEY (to_location_id) REFERENCES location (location_id),
  CONSTRAINT fk_transaction_inbound FOREIGN KEY (inbound_order_line_id) REFERENCES inbound_order_line (inbound_order_line_id),
  CONSTRAINT fk_transaction_outbound FOREIGN KEY (outbound_order_line_id) REFERENCES outbound_order_line (outbound_order_line_id)
) COMMENT = '재고 이동 이력';

-- ───────── 조회용 뷰 ─────────

-- 칸별 남은 공간. 부피로만 계산하므로 모양 때문에 안 들어가는 경우는 걸러내지 못한다.
CREATE OR REPLACE SQL SECURITY INVOKER VIEW v_location_usage AS
SELECT
  l.location_id,
  l.code AS location_code,
  z.code AS zone_code,
  l.width_cm * l.depth_cm * l.height_cm AS capacity_cm3,
  COALESCE(SUM(i.quantity * it.width_cm * it.depth_cm * it.height_cm), 0) AS used_cm3,
  l.width_cm * l.depth_cm * l.height_cm
    - COALESCE(SUM(i.quantity * it.width_cm * it.depth_cm * it.height_cm), 0) AS free_cm3,
  COALESCE(SUM(i.quantity * it.weight_kg), 0) AS used_weight_kg,
  l.max_weight_kg
FROM location l
JOIN zone z ON z.zone_id = l.zone_id
LEFT JOIN inventory i ON i.location_id = l.location_id
LEFT JOIN item it ON it.item_id = i.item_id
GROUP BY l.location_id, z.zone_id;
