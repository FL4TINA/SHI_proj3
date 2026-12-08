#!/bin/bash
# 앱 계정에 wms DB 권한을 준다. SQL 파일은 .env 값을 읽지 못해서 셸 스크립트로 둔다.
MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql -uroot -e "GRANT ALL PRIVILEGES ON wms.* TO '$MYSQL_USER'@'%';"
