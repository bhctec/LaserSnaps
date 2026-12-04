using System;

namespace LaserSnaps.Services.Device
{
    internal enum ReplyStatus
    {
        Unknown,
        Accepted,
        Busy,
        TimedOut,
        Unsupported
    }

    internal sealed class ProtocolFrame
    {
        internal const int Size = 90;
        internal const int ArgumentStart = 8;
        internal const int ArgumentCapacity = 80;

        private const int TransactionIndex = 1;
        private const int ClassIndex = 6;
        private const int CommandIndex = 7;
        private const int CheckIndex = 88;
        private const int CheckedFrom = 2;
        private const int BusyStatus = 0x01;
        private const int AcceptedStatus = 0x02;
        private const int TimeoutStatus = 0x04;
        private const int UnsupportedStatus = 0x05;

        private readonly byte[] _raw;

        private ProtocolFrame(byte[] raw)
        {
            _raw = raw;
        }

        internal byte[] Raw
        {
            get { return _raw; }
        }

        internal static ProtocolFrame Request(int transaction, byte commandClass, byte commandId,
            byte[] arguments, int argumentCount)
        {
            var raw = new byte[Size];
            raw[0] = 0x00;
            raw[TransactionIndex] = transaction >= 1 && transaction <= 255 ? (byte)transaction : (byte)0xFF;
            raw[ClassIndex] = commandClass;
            raw[CommandIndex] = commandId;

            int count = Math.Max(0, Math.Min(ArgumentCapacity, argumentCount));
            raw[5] = (byte)count;
            if (arguments != null && arguments.Length > 0)
                Buffer.BlockCopy(arguments, 0, raw, ArgumentStart, Math.Min(arguments.Length, ArgumentCapacity));

            raw[CheckIndex] = CheckByte(raw);
            return new ProtocolFrame(raw);
        }

        internal static ProtocolFrame FromBytes(byte[] raw)
        {
            if (raw == null || raw.Length != Size) return null;
            return new ProtocolFrame(raw);
        }

        internal bool Accepts(ProtocolFrame request)
        {
            if (request == null) return false;
            byte[] reply = _raw;
            byte[] sent = request._raw;
            if (reply == null || reply.Length != Size) return false;
            if (sent == null || sent.Length != Size) return false;
            if (reply[2] != 0 || reply[3] != 0) return false;
            if (reply[ClassIndex] != sent[ClassIndex]) return false;
            if (reply[CommandIndex] != sent[CommandIndex]) return false;
            if (reply[TransactionIndex] != sent[TransactionIndex]) return false;
            return reply[CheckIndex] == CheckByte(reply);
        }

        internal ReplyStatus ReadStatus()
        {
            switch (_raw != null && _raw.Length > 0 ? _raw[0] : -1)
            {
                case AcceptedStatus: return ReplyStatus.Accepted;
                case BusyStatus: return ReplyStatus.Busy;
                case TimeoutStatus: return ReplyStatus.TimedOut;
                case UnsupportedStatus: return ReplyStatus.Unsupported;
                default: return ReplyStatus.Unknown;
            }
        }

        internal byte[] CopyArguments()
        {
            var block = new byte[ArgumentCapacity];
            if (_raw != null && _raw.Length >= ArgumentStart + ArgumentCapacity)
                Buffer.BlockCopy(_raw, ArgumentStart, block, 0, ArgumentCapacity);
            return block;
        }

        private static byte CheckByte(byte[] frame)
        {
            int acc = 0;
            for (int i = CheckedFrom; i < CheckIndex; i++) acc ^= frame[i];
            return (byte)acc;
        }
    }
}


