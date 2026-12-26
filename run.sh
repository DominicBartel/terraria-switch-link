#!/bin/bash
# Keeps the server's console open on a pipe, so "docker stop" can type "exit" and the world is saved.
rm -f /tmp/console; mkfifo /tmp/console; exec 3<>/tmp/console
/opt/terraria/TerrariaServer.bin.x86_64 -config /data/serverconfig.txt <&3 &
pid=$!
trap 'echo exit >&3' TERM INT
wait $pid; while kill -0 $pid 2>/dev/null; do wait $pid; done
