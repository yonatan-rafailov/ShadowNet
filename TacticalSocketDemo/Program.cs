// ייבוא ספריית הבסיס של המערכת
using System;
// ייבוא ספריית כתובות הרשת
using System.Net;
// ייבוא ספריית הסוקטים לתקשורת ישירה
using System.Net.Sockets;
// ייבוא ספריית ההצפנה של מיקרוסופט
using System.Security.Cryptography;
// ייבוא ספריית קידוד הטקסט
using System.Text;

// הגדרת מרחב השמות של דמו הסוקטים
namespace TacticalSocketDemo;

// מחלקה ראשית לתקשורת סוקטים מוצפנת ומאובטחת
class Program
{
    // כתובת השרת המקומית להאזנה ולהתחברות
    private const string ServerIp = "127.0.0.1";
    // מספר הפורט של תקשורת הסוקט
    private const int ServerPort = 5050;
    // גודל חבילה מקסימלי בבתים למניעת קריסה או הצפת זיכרון
    private const int MaxPacketBytes = 4096;

    // פונקציה שמחזירה מפתח הצפנה ממשתנה סביבה בלבד ללא מפתח קבוע בקוד
    private static byte[]? GetSharedKey()
    {
        // קריאת סיסמת הערוץ ממשתנה הסביבה של המערכת
        string? secret = Environment.GetEnvironmentVariable("SHADOWNET_SOCKET_KEY");
        // בדיקה שמשתנה הסביבה קיים ואינו קצר מדי
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 8)
        {
            // הדפסת הסבר ברור ללא הפלת התוכנית
            Console.WriteLine("Set SHADOWNET_SOCKET_KEY environment variable (min 8 chars) before running.");
            // החזרת ריק לעצירה מסודרת
            return null;
        }

        // הפקת מפתח קבוע באורך 256 ביט בעזרת גיבוב
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    // פונקציה שמצפינה הודעת טקסט בעזרת אלגוריתם AES-GCM
    private static byte[] EncryptMessage(string plainText, byte[] key)
    {
        // המרת הטקסט הגלוי למערך בתים
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        // יצירת ערך חד פעמי אקראי באורך 12 בתים לכל הודעה
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        // מערך לשמירת תג האימות שמונע שינוי של ההודעה בדרך
        byte[] tag = new byte[16];
        // מערך לשמירת התוכן המוצפן
        byte[] cipherBytes = new byte[plainBytes.Length];

        // יצירת מופע הצפנה מאובטח עם גודל תג של 16 בתים
        using var aes = new AesGcm(key, 16);
        // ביצוע ההצפנה וחישוב תג האימות
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        // איחוד הערך החד פעמי התג והתוכן המוצפן לחבילה אחת
        byte[] packet = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        // העתקת הערך החד פעמי לתחילת החבילה
        Buffer.BlockCopy(nonce, 0, packet, 0, nonce.Length);
        // העתקת תג האימות מיד אחריו
        Buffer.BlockCopy(tag, 0, packet, nonce.Length, tag.Length);
        // העתקת התוכן המוצפן לסוף החבילה
        Buffer.BlockCopy(cipherBytes, 0, packet, nonce.Length + tag.Length, cipherBytes.Length);
        // החזרת החבילה המוכנה לשליחה
        return packet;
    }

    // פונקציה שמפענחת חבילה מוצפנת ומוודאת שלא זויפה בדרך
    private static string DecryptMessage(byte[] packet, byte[] key)
    {
        // בדיקה שהחבילה מכילה לפחות את הכותרות הבסיסיות ואינה חורגת מהמותר
        if (packet.Length < 28 || packet.Length > MaxPacketBytes)
        {
            // זריקת שגיאה על חבילה פגומה
            throw new CryptographicException("Invalid packet size.");
        }

        // חילוץ הערך החד פעמי מההתחלה
        byte[] nonce = packet[..12];
        // חילוץ תג האימות
        byte[] tag = packet[12..28];
        // חילוץ התוכן המוצפן
        byte[] cipherBytes = packet[28..];
        // מערך לקבלת הטקסט המפוענח
        byte[] plainBytes = new byte[cipherBytes.Length];

        // יצירת מופע פענוח עם גודל תג של 16 בתים
        using var aes = new AesGcm(key, 16);
        // פענוח ובדיקה אוטומטית שתג האימות תקין
        aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
        // המרת הבתים המפוענחים בחזרה לטקסט קריא
        return Encoding.UTF8.GetString(plainBytes);
    }

    // פונקציית עזר לשליחת חבילה עם קידומת אורך של ארבעה בתים
    private static void SendPacket(Socket socket, byte[] packet)
    {
        // המרת אורך החבילה למערך של ארבעה בתים
        byte[] lengthPrefix = BitConverter.GetBytes(packet.Length);
        // שליחת האורך תחילה כדי שהצד השני ידע כמה לקרוא
        socket.Send(lengthPrefix);
        // שליחת גוף ההודעה המוצפן
        socket.Send(packet);
    }

    // פונקציית עזר שקוראת מספר בתים מדויק מהסוקט כדי למנוע חיתוך הודעות
    private static byte[]? ReceiveExact(Socket socket, int count)
    {
        // מערך בגודל המדויק המבוקש
        byte[] data = new byte[count];
        // מונה בתים שכבר נקראו
        int totalRead = 0;

        // לולאה עד שקוראים את כל הבתים שהובטחו
        while (totalRead < count)
        {
            // קריאת החלק הבא מהסוקט
            int read = socket.Receive(data, totalRead, count - totalRead, SocketFlags.None);
            // אם הוחזר אפס החיבור נסגר
            if (read == 0)
            {
                // החזרת ריק כי הצד השני התנתק
                return null;
            }
            // הוספת כמות הבתים למונה
            totalRead += read;
        }

        // החזרת המערך המלא
        return data;
    }

    // פונקציית עזר לקריאת חבילה שלמה עם בדיקת גודל מקסימלי
    private static byte[]? ReceivePacket(Socket socket)
    {
        // קריאת ארבעת בתי האורך מתחילת ההודעה
        byte[]? lengthBytes = ReceiveExact(socket, 4);
        // בדיקה אם החיבור נסגר
        if (lengthBytes == null)
        {
            // החזרת ריק
            return null;
        }

        // המרת ארבעת הבתים למספר שלם המייצג את אורך ההודעה
        int packetLength = BitConverter.ToInt32(lengthBytes, 0);
        // בדיקה שהאורך חוקי ואינו חורג מהגבול המותר למניעת קריסת זיכרון
        if (packetLength < 28 || packetLength > MaxPacketBytes)
        {
            // זריקת שגיאה על חבילה לא חוקית
            throw new InvalidOperationException("Packet length out of allowed range.");
        }

        // קריאת גוף החבילה המלא במדויק
        return ReceiveExact(socket, packetLength);
    }

    // נקודת הכניסה הראשית של התוכנית
    static void Main(string[] args)
    {
        // קריאת בחירת המשתמש מהמקלדת 1 לשרת או 2 ללקוח
        string choice = Console.ReadLine()?.Trim() ?? "1";

        // בדיקה איזה מצב נבחר
        if (choice == "1")
        {
            // הפעלת מצב שרת
            RunServer();
        }
        else if (choice == "2")
        {
            // הפעלת מצב לקוח
            RunClient();
        }
    }

    // פונקציית השרת שמאזינה ומפענחת הודעות נכנסות
    public static void RunServer()
    {
        // טעינת מפתח ההצפנה ממשתנה הסביבה
        byte[]? key = GetSharedKey();
        // עצירה מסודרת אם המפתח חסר
        if (key == null)
        {
            // יציאה בטוחה
            return;
        }

        // יצירת סוקט האזנה בתקשורת TCP
        Socket listenerSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        try
        {
            // המרת כתובת השרת
            IPAddress ip = IPAddress.Parse(ServerIp);
            // יצירת נקודת קצה מקומית
            IPEndPoint endPoint = new IPEndPoint(ip, ServerPort);
            // קישור הסוקט לכתובת ולפורט
            listenerSocket.Bind(endPoint);
            // מעבר למצב האזנה לחיבורים
            listenerSocket.Listen(10);

            // המתנה וקבלת לקוח מתחבר
            Socket clientSocket = listenerSocket.Accept();

            // לולאת קבלת הודעות שלמות מהלקוח
            while (true)
            {
                // קריאת חבילה שלמה מהלקוח
                byte[]? packet = ReceivePacket(clientSocket);
                // יציאה אם הלקוח סגר את החיבור
                if (packet == null)
                {
                    // הפסקת הלולאה
                    break;
                }

                // פענוח ההודעה ואימות שלמותה
                string receivedText = DecryptMessage(packet, key);
                // הדפסת ההודעה המפוענחת למסך
                Console.WriteLine(receivedText);

                // בדיקה אם הלקוח ביקש לסיים
                if (receivedText.Trim().ToLower() == "exit")
                {
                    // יציאה מהלולאה
                    break;
                }

                // הכנת תשובת אישור מוצפנת
                byte[] encryptedReply = EncryptMessage("OK " + receivedText, key);
                // שליחת התשובה המוצפנת עם קידומת אורך
                SendPacket(clientSocket, encryptedReply);
            }

            // סגירה מסודרת של חיבור הלקוח
            clientSocket.Shutdown(SocketShutdown.Both);
            // שחרור משאבי הסוקט
            clientSocket.Close();
        }
        catch (Exception ex)
        {
            // הדפסת שגיאה נקייה בלי להפיל את התוכנית
            Console.WriteLine($"Socket error {ex.Message}");
        }
        finally
        {
            // סגירת סוקט ההאזנה של השרת
            listenerSocket.Close();
        }
    }

    // פונקציית הלקוח שמתחברת ושולחת הודעות מוצפנות
    public static void RunClient()
    {
        // טעינת מפתח ההצפנה ממשתנה הסביבה
        byte[]? key = GetSharedKey();
        // עצירה מסודרת אם המפתח חסר
        if (key == null)
        {
            // יציאה בטוחה
            return;
        }

        // יצירת סוקט לקוח בתקשורת TCP
        Socket clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        try
        {
            // המרת כתובת השרת
            IPAddress ip = IPAddress.Parse(ServerIp);
            // יצירת נקודת קצה של השרת
            IPEndPoint serverEndPoint = new IPEndPoint(ip, ServerPort);
            // התחברות לשרת
            clientSocket.Connect(serverEndPoint);

            // לולאת שליחת הודעות
            while (true)
            {
                // קריאת הודעה מהמקלדת
                string message = Console.ReadLine() ?? "";
                // דילוג על שורות ריקות
                if (string.IsNullOrWhiteSpace(message))
                {
                    // המשך להמתנה לקלט
                    continue;
                }

                // הגבלת אורך הודעה לפני הצפנה למניעת חריגה מגודל החבילה
                if (Encoding.UTF8.GetByteCount(message) > MaxPacketBytes - 28)
                {
                    // הדפסת אזהרה על הודעה ארוכה מדי
                    Console.WriteLine("Message too long.");
                    // דילוג על השליחה
                    continue;
                }

                // הצפנת ההודעה ושליחתה לשרת עם קידומת אורך
                byte[] encryptedMsg = EncryptMessage(message, key);
                // שליחת החבילה המוצפנת
                SendPacket(clientSocket, encryptedMsg);

                // יציאה אם המשתמש הקליד פקודת סיום
                if (message.Trim().ToLower() == "exit")
                {
                    // הפסקת הלולאה
                    break;
                }

                // קבלת תשובה מוצפנת שלמה מהשרת
                byte[]? replyPacket = ReceivePacket(clientSocket);
                // בדיקה שהתקבלה תשובה
                if (replyPacket != null)
                {
                    // פענוח התשובה מהשרת
                    string serverReply = DecryptMessage(replyPacket, key);
                    // הדפסת התשובה המפוענחת
                    Console.WriteLine(serverReply);
                }
            }

            // סגירה מסודרת של הסוקט
            clientSocket.Shutdown(SocketShutdown.Both);
            // שחרור הסוקט
            clientSocket.Close();
        }
        catch (Exception ex)
        {
            // הדפסת שגיאה נקייה במקרה של ניתוק או בעיית הצפנה
            Console.WriteLine($"Client error {ex.Message}");
        }
    }
}
