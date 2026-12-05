using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ShadowNet.Server;

// סוגי חבילות בפרוטוקול הסוקטים הבינארי
public enum PacketType : byte
{
    Handshake = 0,
    Auth = 1,
    Chat = 2,
    Ping = 3,
    Ack = 4,
    Error = 5
}

// מימוש הצפנה דינמית לכל חיבור באמצעות ECDH ו-AES-256-GCM
public class AesGcmPacketCipher : IPacketCipher
{
    private readonly byte[] _key;

    public AesGcmPacketCipher(byte[] derivedKey)
    {
        _key = derivedKey;
    }

    public AesGcmPacketCipher(string masterSecret)
    {
        byte[] ikm = Encoding.UTF8.GetBytes(masterSecret);
        byte[] salt = Encoding.UTF8.GetBytes("ShadowNet-TCP-Salt");
        byte[] info = Encoding.UTF8.GetBytes("TacticalSocketKey");
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt, info);
    }

    public byte[] Encrypt(byte[] plainBytes)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] cipher = new byte[plainBytes.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        byte[] output = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, output, 0, 12);
        Buffer.BlockCopy(tag, 0, output, 12, 16);
        Buffer.BlockCopy(cipher, 0, output, 28, cipher.Length);
        return output;
    }

    public byte[] Decrypt(byte[] packetBytes)
    {
        if (packetBytes.Length < 28) throw new CryptographicException("Invalid packet length.");
        byte[] nonce = packetBytes[..12];
        byte[] tag = packetBytes[12..28];
        byte[] cipher = packetBytes[28..];
        byte[] plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}

// שרת סוקטים מרובה לקוחות עם החלפת מפתחות ECDH לכל חיבור והגנה משידור חוזר
public class TacticalTcpService
{
    private readonly int _port;
    private Thread? _listenerThread;
    private volatile bool _running;
    private int _connectedClients;
    private long _relayedPackets;

    public TacticalTcpService(int port, IPacketCipher? _ = null)
    {
        _port = port;
    }

    public int ConnectedClients => _connectedClients;
    public long RelayedPackets => Interlocked.Read(ref _relayedPackets);

    // הפעלת שרת הסוקטים על תהליכון רקע ייעודי
    public void Start()
    {
        if (_running) return;
        _running = true;
        _listenerThread = new Thread(AcceptLoop)
        {
            IsBackground = true,
            Name = "ShadowNet-TcpListener"
        };
        _listenerThread.Start();
    }

    // שליחת חבילה מוצפנת דרך חיבור סוקט אמיתי עם ECDH ומספר סידורי
    public bool RelayPacket(PacketType type, string payload)
    {
        try
        {
            using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;
            client.Connect(new IPEndPoint(IPAddress.Loopback, _port));

            using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            byte[] clientPub = ecdh.PublicKey.ExportSubjectPublicKeyInfo();

            // קבלת מפתח ציבורי מהשרת ושליחת מפתח הלקוח
            byte[] serverPub = ReceiveRawFrame(client);
            if (serverPub.Length == 0) return false;
            SendRawFrame(client, PacketType.Handshake, clientPub);

            using var serverPubKey = ECDiffieHellman.Create();
            serverPubKey.ImportSubjectPublicKeyInfo(serverPub, out _);
            byte[] shared = ecdh.DeriveKeyMaterial(serverPubKey.PublicKey);
            byte[] sessionKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32,
                Encoding.UTF8.GetBytes("ShadowNet-ECDH"), Encoding.UTF8.GetBytes("SessionKey"));

            IPacketCipher connCipher = new AesGcmPacketCipher(sessionKey);
            SendEncryptedFrame(client, connCipher, type, 1, Encoding.UTF8.GetBytes(payload));
            var ack = ReceiveEncryptedFrame(client, connCipher);
            return ack != null && ack.Value.Type == PacketType.Ack;
        }
        catch
        {
            return false;
        }
    }

    private void AcceptLoop()
    {
        try
        {
            using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, _port));
            listener.Listen(32);

            while (_running)
            {
                Socket client = listener.Accept();
                Task.Run(() => HandleClient(client));
            }
        }
        catch
        {
            // עצירה נקייה אם הפורט תפוס או נסגר
        }
    }

    private void HandleClient(Socket client)
    {
        Interlocked.Increment(ref _connectedClients);
        try
        {
            using (client)
            {
                client.ReceiveTimeout = 30000;
                client.SendTimeout = 10000;

                // החלפת מפתחות ECDH ייחודית לחיבור זה
                using var serverEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                SendRawFrame(client, PacketType.Handshake, serverEcdh.PublicKey.ExportSubjectPublicKeyInfo());

                byte[] clientPub = ReceiveRawFrame(client);
                if (clientPub.Length == 0) return;

                using var peerKey = ECDiffieHellman.Create();
                peerKey.ImportSubjectPublicKeyInfo(clientPub, out _);
                byte[] shared = serverEcdh.DeriveKeyMaterial(peerKey.PublicKey);
                byte[] connKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32,
                    Encoding.UTF8.GetBytes("ShadowNet-ECDH"), Encoding.UTF8.GetBytes("SessionKey"));

                IPacketCipher connCipher = new AesGcmPacketCipher(connKey);
                int lastSeq = 0;

                while (_running)
                {
                    var frame = ReceiveEncryptedFrame(client, connCipher);
                    if (frame == null) break;

                    // הגנה משידור חוזר באמצעות בדיקת מספר סידורי עולה
                    if (frame.Value.Seq <= lastSeq)
                    {
                        SendEncryptedFrame(client, connCipher, PacketType.Error, lastSeq, Encoding.UTF8.GetBytes("REPLAY_DETECTED"));
                        break;
                    }
                    lastSeq = frame.Value.Seq;
                    Interlocked.Increment(ref _relayedPackets);

                    byte[] reply = frame.Value.Type == PacketType.Ping
                        ? Encoding.UTF8.GetBytes("PONG")
                        : Encoding.UTF8.GetBytes($"ACK:{frame.Value.Type}:{lastSeq}");
                    SendEncryptedFrame(client, connCipher, PacketType.Ack, lastSeq, reply);
                }
            }
        }
        catch
        {
            // סגירה בטוחה של לקוח במקרה של תקלה או פקיעת זמן
        }
        finally
        {
            Interlocked.Decrement(ref _connectedClients);
        }
    }

    private static void SendRawFrame(Socket socket, PacketType type, byte[] data)
    {
        byte[] lenBytes = BitConverter.GetBytes(data.Length);
        byte[] frame = new byte[1 + 4 + data.Length];
        frame[0] = (byte)type;
        Buffer.BlockCopy(lenBytes, 0, frame, 1, 4);
        Buffer.BlockCopy(data, 0, frame, 5, data.Length);
        socket.Send(frame);
    }

    private static byte[] ReceiveRawFrame(Socket socket)
    {
        byte[] header = ReceiveExact(socket, 5);
        if (header.Length < 5) return Array.Empty<byte>();
        int len = BitConverter.ToInt32(header, 1);
        if (len <= 0 || len > 8192) return Array.Empty<byte>();
        return ReceiveExact(socket, len);
    }

    private static void SendEncryptedFrame(Socket socket, IPacketCipher cipher, PacketType type, int seq, byte[] plainPayload)
    {
        byte[] withSeq = new byte[4 + plainPayload.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(seq), 0, withSeq, 0, 4);
        Buffer.BlockCopy(plainPayload, 0, withSeq, 4, plainPayload.Length);

        byte[] encrypted = cipher.Encrypt(withSeq);
        SendRawFrame(socket, type, encrypted);
    }

    private static (PacketType Type, int Seq, byte[] Payload)? ReceiveEncryptedFrame(Socket socket, IPacketCipher cipher)
    {
        byte[] header = ReceiveExact(socket, 5);
        if (header.Length < 5) return null;

        PacketType type = (PacketType)header[0];
        int len = BitConverter.ToInt32(header, 1);
        if (len < 32 || len > 65536) return null;

        byte[] encrypted = ReceiveExact(socket, len);
        if (encrypted.Length < len) return null;

        byte[] plainWithSeq = cipher.Decrypt(encrypted);
        if (plainWithSeq.Length < 4) return null;

        int seq = BitConverter.ToInt32(plainWithSeq, 0);
        byte[] payload = plainWithSeq[4..];
        return (type, seq, payload);
    }

    private static byte[] ReceiveExact(Socket socket, int length)
    {
        byte[] buffer = new byte[length];
        int totalRead = 0;
        while (totalRead < length)
        {
            int read = socket.Receive(buffer, totalRead, length - offsetOrZero(totalRead), SocketFlags.None);
            if (read <= 0) return Array.Empty<byte>();
            totalRead += read;
        }
        return buffer;
    }

    private static int offsetOrZero(int v) => v;
}
