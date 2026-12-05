using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TacticalSocketDemo;

// סוגי הודעות בפרוטוקול התקשורת הבינארי
public enum PacketType : byte
{
    Handshake = 0,
    Auth = 1,
    Chat = 2,
    Ping = 3,
    Ack = 4,
    Error = 5
}

// ממשק להצפנה ופענוח של חבילות תקשורת
public interface ITacticalCipher
{
    byte[] Encrypt(byte[] plainBytes);
    byte[] Decrypt(byte[] encryptedBytes);
}

// מימוש הצפנה דינמית לכל חיבור עם ECDH HKDF ו-AES-256-GCM
public class AesGcmTacticalCipher : ITacticalCipher
{
    private readonly byte[] _key;

    public AesGcmTacticalCipher(byte[] derivedKey)
    {
        _key = derivedKey;
    }

    public byte[] Encrypt(byte[] plainBytes)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] cipher = new byte[plainBytes.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        byte[] combined = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(cipher, 0, combined, 28, cipher.Length);
        return combined;
    }

    public byte[] Decrypt(byte[] encryptedBytes)
    {
        if (encryptedBytes.Length < 28) throw new CryptographicException("Invalid frame.");
        byte[] nonce = encryptedBytes[..12];
        byte[] tag = encryptedBytes[12..28];
        byte[] cipher = encryptedBytes[28..];
        byte[] plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}

// מחלקת עזר למסגור חבילות והחלפת מפתחות ECDH לכל חיבור
public static class PacketFraming
{
    private const int MaxPacketBytes = 8192;

    public static ITacticalCipher PerformEcdhHandshake(Socket socket, bool isServer)
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] myPub = ecdh.PublicKey.ExportSubjectPublicKeyInfo();
        byte[] peerPub;

        if (isServer)
        {
            SendRaw(socket, PacketType.Handshake, myPub);
            peerPub = ReceiveRaw(socket);
        }
        else
        {
            peerPub = ReceiveRaw(socket);
            SendRaw(socket, PacketType.Handshake, myPub);
        }

        using var peerKey = ECDiffieHellman.Create();
        peerKey.ImportSubjectPublicKeyInfo(peerPub, out _);
        byte[] shared = ecdh.DeriveKeyMaterial(peerKey.PublicKey);
        byte[] derived = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32,
            Encoding.UTF8.GetBytes("TacticalSocket-ECDH"), Encoding.UTF8.GetBytes("SessionKey"));
        return new AesGcmTacticalCipher(derived);
    }

    public static void SendFrame(Socket socket, ITacticalCipher cipher, PacketType type, int seq, string message)
    {
        byte[] msgBytes = Encoding.UTF8.GetBytes(message);
        byte[] withSeq = new byte[4 + msgBytes.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(seq), 0, withSeq, 0, 4);
        Buffer.BlockCopy(msgBytes, 0, withSeq, 4, msgBytes.Length);

        byte[] encrypted = cipher.Encrypt(withSeq);
        SendRaw(socket, type, encrypted);
    }

    public static (PacketType Type, int Seq, string Message)? ReceiveFrame(Socket socket, ITacticalCipher cipher)
    {
        byte[] header = ReceiveExact(socket, 5);
        if (header.Length < 5) return null;

        PacketType type = (PacketType)header[0];
        int length = BitConverter.ToInt32(header, 1);
        if (length < 32 || length > MaxPacketBytes)
        {
            throw new InvalidOperationException("Frame length out of bounds.");
        }

        byte[] payload = ReceiveExact(socket, length);
        if (payload.Length < length) return null;

        byte[] plainWithSeq = cipher.Decrypt(payload);
        if (plainWithSeq.Length < 4) return null;

        int seq = BitConverter.ToInt32(plainWithSeq, 0);
        string msg = Encoding.UTF8.GetString(plainWithSeq, 4, plainWithSeq.Length - 4);
        return (type, seq, msg);
    }

    private static void SendRaw(Socket socket, PacketType type, byte[] data)
    {
        byte[] lenBytes = BitConverter.GetBytes(data.Length);
        byte[] frame = new byte[1 + 4 + data.Length];
        frame[0] = (byte)type;
        Buffer.BlockCopy(lenBytes, 0, frame, 1, 4);
        Buffer.BlockCopy(data, 0, frame, 5, data.Length);
        socket.Send(frame);
    }

    private static byte[] ReceiveRaw(Socket socket)
    {
        byte[] header = ReceiveExact(socket, 5);
        if (header.Length < 5) throw new InvalidOperationException("Handshake header missing.");
        int len = BitConverter.ToInt32(header, 1);
        if (len <= 0 || len > MaxPacketBytes) throw new InvalidOperationException("Invalid handshake length.");
        return ReceiveExact(socket, len);
    }

    private static byte[] ReceiveExact(Socket socket, int length)
    {
        byte[] buffer = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int read = socket.Receive(buffer, offset, length - offset, SocketFlags.None);
            if (read <= 0) return Array.Empty<byte>();
            offset += read;
        }
        return buffer;
    }
}

// שרת TCP מרובה לקוחות עם ECDH והגנה משידור חוזר
public class TacticalServer
{
    private readonly string _ip;
    private readonly int _port;
    private volatile bool _running;

    public TacticalServer(string ip, int port)
    {
        _ip = ip;
        _port = port;
    }

    public void Start()
    {
        _running = true;
        var acceptThread = new Thread(AcceptLoop)
        {
            IsBackground = false,
            Name = "TacticalAcceptThread"
        };
        acceptThread.Start();
    }

    private void AcceptLoop()
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Parse(_ip), _port));
        listener.Listen(32);
        Console.WriteLine($"[TacticalServer] ECDH multi-client TCP server listening on {_ip}:{_port}");

        while (_running)
        {
            Socket client = listener.Accept();
            Task.Run(() => HandleClient(client));
        }
    }

    private void HandleClient(Socket client)
    {
        try
        {
            using (client)
            {
                client.ReceiveTimeout = 30000;
                client.SendTimeout = 10000;

                ITacticalCipher cipher = PacketFraming.PerformEcdhHandshake(client, true);
                int lastSeq = 0;

                while (_running)
                {
                    var frame = PacketFraming.ReceiveFrame(client, cipher);
                    if (frame == null) break;

                    if (frame.Value.Seq <= lastSeq)
                    {
                        PacketFraming.SendFrame(client, cipher, PacketType.Error, lastSeq, "REPLAY_BLOCKED");
                        break;
                    }
                    lastSeq = frame.Value.Seq;

                    if (frame.Value.Type == PacketType.Ping)
                    {
                        PacketFraming.SendFrame(client, cipher, PacketType.Ack, lastSeq, "PONG");
                    }
                    else
                    {
                        Console.WriteLine($"[{frame.Value.Type} #{lastSeq}] {frame.Value.Message}");
                        PacketFraming.SendFrame(client, cipher, PacketType.Ack, lastSeq, $"ACK #{lastSeq}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TacticalServer] Client closed safely ({ex.Message})");
        }
    }
}

// לקוח סוקטים עם Heartbeat תקופתי והתחברות מחדש אוטומטית
public class TacticalClient
{
    private readonly string _ip;
    private readonly int _port;
    private int _seq;

    public TacticalClient(string ip, int port)
    {
        _ip = ip;
        _port = port;
    }

    public void RunInteractive()
    {
        while (true)
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                socket.ReceiveTimeout = 15000;
                socket.SendTimeout = 10000;
                socket.Connect(new IPEndPoint(IPAddress.Parse(_ip), _port));

                ITacticalCipher cipher = PacketFraming.PerformEcdhHandshake(socket, false);
                _seq = 0;
                object sendLock = new();

                PacketFraming.SendFrame(socket, cipher, PacketType.Auth, ++_seq, "HANDSHAKE");
                var authAck = PacketFraming.ReceiveFrame(socket, cipher);
                Console.WriteLine($"[Connected ECDH] {authAck?.Message}");

                // תהליכון Heartbeat לשמירה על חיבור חי כל 10 שניות
                bool active = true;
                Task.Run(() =>
                {
                    while (active)
                    {
                        Thread.Sleep(10000);
                        if (!active) break;
                        try
                        {
                            lock (sendLock)
                            {
                                PacketFraming.SendFrame(socket, cipher, PacketType.Ping, ++_seq, "PING");
                                PacketFraming.ReceiveFrame(socket, cipher);
                            }
                        }
                        catch { active = false; }
                    }
                });

                while (active)
                {
                    Console.Write("Message (or exit) > ");
                    string? line = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(line) || line.Equals("exit", StringComparison.OrdinalIgnoreCase))
                    {
                        active = false;
                        return;
                    }

                    lock (sendLock)
                    {
                        PacketFraming.SendFrame(socket, cipher, PacketType.Chat, ++_seq, line);
                        var ack = PacketFraming.ReceiveFrame(socket, cipher);
                        Console.WriteLine($"[Server] {ack?.Message}");
                    }
                }
            }
            catch
            {
                Console.WriteLine("[TacticalClient] Connection lost. Reconnecting in 3s...");
                Thread.Sleep(3000);
            }
        }
    }
}

class Program
{
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("client", StringComparison.OrdinalIgnoreCase))
        {
            new TacticalClient("127.0.0.1", 5050).RunInteractive();
        }
        else
        {
            new TacticalServer("127.0.0.1", 5050).Start();
        }
    }
}
