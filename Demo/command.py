#!/usr/bin/env python3
"""Command a running Demo program: one net per datagram, in the frame Lib/Commanding.src's CmdReceiver takes.

    python Demo/command.py alarm.gps_lost_inhibit=true
    python Demo/command.py alarm.off_range_1_value2_operator=60 alarm.off_range_1_value2_override=true
    python Demo/command.py alarm.falling_reset=true
    python Demo/command.py --list

Each net's type, the node that takes it and the service it arrives on come from the JSON the receiver wrote
when the program was built, Demo/build/<block>.json, so nothing here is configured by hand.

Frame, little-endian:

    0   u8        2, a command
    1   7 bytes   the node's name, zero-padded
    8   i64       the sender's wall clock, which the vehicle never reads
    16  u32       CRC-32 of the net's name
    20  u8        the value's TypeCode, then three bytes of padding
    24  8 bytes   the value at its own width, zero-extended
"""
import argparse
import json
import os
import socket
import struct
import sys
import time
import zlib

FRAME_COMMAND = 2
NODE_LEN = 7

# TypeCode -> how its value packs, in the order Commanding.src's CmdTypeCode lists them.
PACK = ["<B", "<B", "<H", "<I", "<Q", "<b", "<h", "<i", "<q", "<f", "<d"]


def endpoint(service):
    """Services.src's ServiceEndpoint: a service's position counted from 239.1.1.1:8000."""
    return "239.1.1.%d" % (1 + service), 8000 + service


def parse(command, text):
    """A value's text read as the net's type says, an enum by member name."""
    code = command["code"]
    if "members" in command:
        if text not in command["members"]:
            raise ValueError("%s is one of %s" % (command["name"], ", ".join(command["members"])))
        return command["members"].index(text)
    if code == 0:
        if text.lower() not in ("true", "false", "1", "0"):
            raise ValueError("%s is a bool: true or false" % command["name"])
        return 1 if text.lower() in ("true", "1") else 0
    if code >= 9:
        return float(text)
    return int(text, 0)


def frame(node, command, value):
    name = node.encode("ascii").ljust(NODE_LEN, b"\0")[:NODE_LEN]
    header = struct.pack("<B", FRAME_COMMAND) + name + struct.pack("<qIB3x", time.time_ns(), zlib.crc32(command["name"].encode("ascii")), command["code"])
    return header + struct.pack(PACK[command["code"]], value).ljust(8, b"\0")


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    parser = argparse.ArgumentParser(description="send a Demo program's CmdReceiver one command per name=value")
    parser.add_argument("assignments", nargs="*", metavar="net=value")
    parser.add_argument("--commands", default=os.path.join(here, "build", "cmd.json"), help="the JSON the receiver wrote at build time")
    parser.add_argument("--node", help="the node addressed, when not the receiver's own")
    parser.add_argument("--count", type=int, default=1, help="repeats of each datagram")
    parser.add_argument("--list", action="store_true", help="print what the receiver takes and stop")
    args = parser.parse_args()

    with open(args.commands) as f:
        receiver = json.load(f)
    commands = {c["name"]: c for c in receiver["commands"]}

    if args.list or not args.assignments:
        for c in receiver["commands"]:
            print("%-48s %s%s" % (c["name"], c["type"], "  (pulse)" if c.get("pulse") else ""))
        return 0

    node = args.node or receiver["node"]
    group, port = endpoint(receiver["service"])

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 1)
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_LOOP, 1)
    named = os.environ.get("ORION_MULTICAST_IF", "")
    if named:
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(named))

    # In the order given, one datagram each, so an operator's value lands before the override that selects it.
    for assignment in args.assignments:
        name, _, text = assignment.partition("=")
        if name not in commands:
            parser.error("%s takes no command '%s'; --list shows what it takes" % (receiver["block"], name))
        value = parse(commands[name], text)
        for _ in range(args.count):
            sock.sendto(frame(node, commands[name], value), (group, port))
        print("%s: %s = %s -> %s:%d, x%d" % (node, name, text, group, port, args.count))
    return 0


if __name__ == "__main__":
    sys.exit(main())
