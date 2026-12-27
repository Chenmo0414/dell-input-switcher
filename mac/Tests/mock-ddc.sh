#!/bin/sh
set -eu
echo "$*" >>trace
case "$*" in
    'display list') cat listing ;;
    'display 11111111-1111-1111-1111-111111111111 get input') cat input ;;
    'display 11111111-1111-1111-1111-111111111111 set input '*)
        if [ -e fail ]; then echo 'simulated DDC failure' >&2; exit 8; fi
        echo "$5" >input ;;
    *) exit 9 ;;
esac
