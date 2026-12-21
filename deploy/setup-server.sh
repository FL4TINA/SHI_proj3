#!/usr/bin/env bash
# 새 Ubuntu 서버에서 처음 한 번만 실행:  bash setup-server.sh
# Docker 설치, 스왑 2 GB, /opt/tetris 폴더와 DB 비밀번호(.env) 만들기
set -euo pipefail

if ! command -v docker >/dev/null; then
  curl -fsSL https://get.docker.com | sudo sh
fi
sudo usermod -aG docker "$USER"

if [ ! -f /swapfile ]; then   # 메모리가 작은 서버에서 MySQL이 죽지 않게
  sudo fallocate -l 2G /swapfile
  sudo chmod 600 /swapfile
  sudo mkswap /swapfile
  sudo swapon /swapfile
  echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab >/dev/null
fi

sudo install -d -o "$USER" -g "$USER" /opt/tetris /opt/tetris/models
if [ ! -f /opt/tetris/.env ]; then
  ( umask 077
    printf 'MYSQL_PASSWORD=%s\nMYSQL_ROOT_PASSWORD=%s\n' "$(openssl rand -hex 16)" "$(openssl rand -hex 16)" > /opt/tetris/.env )
fi
echo "준비 끝. GitHub Actions에서 web 워크플로를 실행하면 배포됩니다."
