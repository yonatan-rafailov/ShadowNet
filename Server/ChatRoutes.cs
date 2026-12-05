namespace ShadowNet.Server;

// מחלקה לניהול נקודות הקצה של הצאט המוצפן אנשי הקשר והבינה המלאכותית
public static class ChatRoutes
{
    public static void Map(
        WebApplication app,
        DatabaseHelper db,
        AuthSessionManager sessionManager,
        TacticalTcpService tcpService,
        HttpClient sharedHttp)
    {
        // שליפת אנשי קשר לצאט עבור משתמש מחובר בלבד כולל סטטוס מחובר אמיתי
        app.MapGet("/api/contacts", (HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            HashSet<int> onlineIds = sessionManager.GetOnlineUserIds();
            var contacts = db.GetChatContacts(session.Email, session.UserId, onlineIds);
            return Results.Ok(contacts);
        });

        // סימון או הסרה של איש קשר ממועדפים
        app.MapPost("/api/contacts/{contactId:int}/favorite", (int contactId, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }
            if (string.IsNullOrEmpty(db.GetUserEmailById(contactId)))
            {
                return Results.NotFound(new { success = false, message = "Contact not found." });
            }

            bool isFav = db.ToggleFavorite(session.UserId, contactId);
            return Results.Ok(new { success = true, isFavorite = isFav });
        });

        // שליפת הודעות השיחה המוצפנות ופענוחן רק עבור בעלי השיחה
        app.MapGet("/api/messages/{contactId:int}", (int contactId, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            var rawMessages = db.GetConversation(session.UserId, contactId);
            var result = rawMessages.Select(m => new
            {
                id = m.Id,
                text = SecurityHelper.DecryptChatMessage(m.EncryptedContent),
                outgoing = (m.SenderId == session.UserId),
                isRead = m.IsRead,
                burnAfterRead = m.BurnAfterRead,
                expiresAt = m.ExpiresAt,
                time = m.CreatedAt.ToLocalTime().ToString("HH:mm"),
                replyTo = string.IsNullOrEmpty(m.ReplyToText) ? "" : SecurityHelper.DecryptChatMessage(m.ReplyToText),
                reactions = m.Reactions
            });

            return Results.Ok(result);
        });

        // שליחת הודעה מוצפנת בדיקת בטיחות AI בפורמט JSON שמירה במסד והפצה בסוקט הטקטי
        app.MapPost("/api/messages", async (SendMessageRequest req, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            if (req.ReceiverId <= 0 || req.ReceiverId == session.UserId || !db.UserIdExists(req.ReceiverId))
            {
                return Results.BadRequest(new { success = false, message = "Invalid recipient." });
            }

            string text = (req.Content ?? "").Trim();
            bool isMediaPayload = text.StartsWith("__VOICE_NOTE__:data:audio/") || text.StartsWith("__DOC_FILE__:");
            int maxLen = isMediaPayload ? 750000 : 2000;
            if (string.IsNullOrEmpty(text) || text.Length > maxLen)
            {
                return Results.BadRequest(new { success = false, message = "Message exceeds allowed length." });
            }

            if (!isMediaPayload)
            {
                var (isToxic, category) = await CheckMessageSafetyAsync(text, sharedHttp);
                if (isToxic)
                {
                    return Results.BadRequest(new
                    {
                        success = false,
                        blockedByAi = true,
                        category = category,
                        message = "Message blocked by AI safety filter."
                    });
                }
            }

            int expireSeconds = (req.ExpireSeconds > 0 && req.ExpireSeconds <= 86400) ? req.ExpireSeconds : 0;
            string encrypted = SecurityHelper.EncryptChatMessage(text);
            string rawReply = (req.ReplyToText ?? "").Trim();
            if (rawReply.Length > 160) rawReply = rawReply.Substring(0, 160);
            string encryptedReply = string.IsNullOrEmpty(rawReply) ? "" : SecurityHelper.EncryptChatMessage(rawReply);

            int msgId = db.SaveMessage(session.UserId, req.ReceiverId, encrypted, req.BurnAfterRead, expireSeconds, encryptedReply);
            tcpService.RelayPacket(PacketType.Chat, $"MSG {session.UserId}->{req.ReceiverId} #{msgId}");

            return Results.Ok(new
            {
                success = true,
                id = msgId,
                relayed = true,
                time = DateTime.Now.ToString("HH:mm")
            });
        });

        // הוספה או הסרה של תגובת אימוגי על הודעה קיימת
        app.MapPost("/api/messages/{messageId:int}/react", (int messageId, ReactMessageRequest req, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            string[] allowedEmojis = { "👍", "❤️", "🔥", "😂" };
            string emoji = (req.Emoji ?? "").Trim();
            if (!allowedEmojis.Contains(emoji))
            {
                return Results.BadRequest(new { success = false, message = "Unsupported reaction." });
            }

            db.ToggleReaction(messageId, session.UserId, emoji);
            return Results.Ok(new { success = true });
        });

        // מחיקת כל השיחה מהשרת וממסד הנתונים בלחיצה אחת
        app.MapDelete("/api/messages/{contactId:int}", (int contactId, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            db.DeleteConversation(session.UserId, contactId);
            return Results.Ok(new { success = true, message = "Conversation wiped." });
        });

        // תרגום אוטומטי חי של הודעות לשפה שהמשתמש בחר
        app.MapPost("/api/translate", async (TranslateRequest req, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            string text = (req.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 1000)
            {
                return Results.BadRequest(new { success = false, message = "Invalid text length." });
            }

            string lang = (req.TargetLang ?? "he").Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(lang, @"^[a-zA-Z]{2,3}(-[a-zA-Z]{2})?$"))
            {
                return Results.BadRequest(new { success = false, message = "Invalid target language." });
            }

            if (string.Equals(lang, "off", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Ok(new { success = true, translated = text });
            }

            try
            {
                string srcLang = "en";
                if (System.Text.RegularExpressions.Regex.IsMatch(text, @"[\u0590-\u05FF]")) srcLang = "he";
                else if (System.Text.RegularExpressions.Regex.IsMatch(text, @"[\u0600-\u06FF]")) srcLang = "ar";
                else if (System.Text.RegularExpressions.Regex.IsMatch(text, @"[\u0400-\u04FF]")) srcLang = "ru";

                if (srcLang == lang)
                {
                    return Results.Ok(new { success = true, translated = text, sourceLang = srcLang });
                }

                string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={srcLang}|{lang}";
                string rawJson = await sharedHttp.GetStringAsync(url);
                using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
                string translated = doc.RootElement.GetProperty("responseData").GetProperty("translatedText").GetString() ?? "";

                if (string.Equals(translated.Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase)
                    && doc.RootElement.TryGetProperty("matches", out var matchesEl)
                    && matchesEl.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var m in matchesEl.EnumerateArray())
                    {
                        string? candidate = m.TryGetProperty("translation", out var trEl) ? trEl.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(candidate)
                            && !string.Equals(candidate.Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            translated = candidate.Trim();
                            break;
                        }
                    }
                }

                return Results.Ok(new { success = true, translated = string.IsNullOrEmpty(translated) ? text : translated, sourceLang = srcLang });
            }
            catch
            {
                return Results.Ok(new { success = false, translated = text, sourceLang = "auto" });
            }
        }).RequireRateLimiting("auth");

        // עוזר בינה מלאכותית מובנה הקשור לפרויקט ShadowNet
        app.MapPost("/api/ai/chat", async (AiChatRequest req, HttpContext ctx) =>
        {
            SessionInfo? session = sessionManager.GetSession(ctx);
            if (session == null)
            {
                return Results.Json(new { success = false, message = "Authentication required." }, statusCode: 401);
            }
            if (!session.ChatUnlocked)
            {
                return Results.Json(new { success = false, message = "Chat verification required." }, statusCode: 403);
            }

            string prompt = (req.Prompt ?? "").Trim();
            if (string.IsNullOrEmpty(prompt) || prompt.Length > 1000)
            {
                return Results.BadRequest(new { success = false, message = "Prompt must be 1-1000 characters." });
            }

            string? geminiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
            if (!string.IsNullOrWhiteSpace(geminiKey))
            {
                try
                {
                    string endpoint = "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent";
                    var contentsList = new List<object>();
                    if (req.History != null)
                    {
                        foreach (var turn in req.History.TakeLast(12))
                        {
                            string t = (turn.Text ?? "").Trim();
                            if (string.IsNullOrEmpty(t)) continue;
                            string role = turn.Role == "model" ? "model" : "user";
                            contentsList.Add(new { role = role, parts = new[] { new { text = t } } });
                        }
                    }
                    contentsList.Add(new { role = "user", parts = new[] { new { text = prompt } } });

                    var payload = new
                    {
                        system_instruction = new
                        {
                            parts = new[] { new { text = "You are Gemini inside ShadowNet, a helpful, natural, conversational AI assistant. Respond naturally in the same language the user writes in (Hebrew or English), just like regular Gemini. You can answer any general question, help write messages, translate, or explain ShadowNet security features (AES-256-GCM encryption, Stego images, Burn on Read, Matrix view, Panic Lock) when asked." } }
                        },
                        contents = contentsList
                    };
                    string jsonBody = System.Text.Json.JsonSerializer.Serialize(payload);
                    using var reqMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
                    reqMsg.Headers.Add("x-goog-api-key", geminiKey);
                    reqMsg.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
                    using var resp = await sharedHttp.SendAsync(reqMsg);
                    if (resp.IsSuccessStatusCode)
                    {
                        string respStr = await resp.Content.ReadAsStringAsync();
                        using var doc = System.Text.Json.JsonDocument.Parse(respStr);
                        string? aiText = doc.RootElement
                            .GetProperty("candidates")[0]
                            .GetProperty("content")
                            .GetProperty("parts")[0]
                            .GetProperty("text")
                            .GetString();
                        if (!string.IsNullOrWhiteSpace(aiText))
                        {
                            return Results.Ok(new { success = true, reply = aiText.Trim(), liveAi = true });
                        }
                    }
                }
                catch
                {
                    // מעבר לתשובת גיבוי מקומית במקרה של תקלה מול השרת החיצוני
                }
            }

            bool isHebrew = System.Text.RegularExpressions.Regex.IsMatch(prompt, @"[\u0590-\u05FF]");
            string lower = prompt.ToLowerInvariant();
            string reply;
            if (lower.Contains("http://") || lower.Contains("password") || lower.Contains("סיסמה") || lower.Contains("קישור") || lower.Contains("phishing") || lower.Contains("חשוד"))
            {
                reply = isHebrew
                    ? "אזהרת אבטחה. לעולם אל תשתף סיסמאות או תפתח קישורי HTTP לא מוצפנים. אם צריך לשלוח פרט רגיש, בחר בתפריט + באפשרות Burn on Read."
                    : "Security Check Warning. Never share passwords or open unencrypted HTTP links. Use Burn on Read in the + menu for sensitive details.";
            }
            else if (lower.Contains("stego") || lower.Contains("תמונה") || lower.Contains("סטגנוגרפיה") || lower.Contains("סוד"))
            {
                reply = isHebrew
                    ? "פיצ'ר Stego Image מחביא טקסט סודי בתוך הפיקסלים של תמונת PNG רגילה. לחץ על כפתור + למטה ובחר Stego Image כדי לנסות."
                    : "Stego Image hides your secret text inside the least-significant bits of a PNG image. Click + and choose Stego Image to try it.";
            }
            else if (lower.Contains("encrypt") || lower.Contains("הצפנה") || lower.Contains("aes") || lower.Contains("אבטחה") || lower.Contains("מאובטח"))
            {
                reply = isHebrew
                    ? "ShadowNet מצפין כל הודעה ב-AES-256-GCM לפני השמירה במסד הנתונים, מגן על הסשן עם עוגיות HttpOnly, ודורש קוד אימות בן 6 ספרות למייל לפני פתיחת הצאט."
                    : "ShadowNet encrypts every message with AES-256-GCM before storing it in PostgreSQL, protects sessions with HttpOnly cookies, and requires a 6-digit email code before unlocking chat.";
            }
            else if (lower.Contains("translate") || lower.Contains("תרגום") || lower.Contains("שפה") || lower.Contains("אנגלית"))
            {
                reply = isHebrew
                    ? "התרגום האוטומטי פעיל. בחר למעלה את שפת היעד שלך, וכל הודעה נכנסת מכל שפה תתורגם אוטומטית עם אפשרות להציג את המקור."
                    : "Auto-Translate is active. Pick your preferred language from the top bar, and incoming messages from any language will translate automatically.";
            }
            else if (lower.Contains("מה נשמע") || lower.Contains("היי") || lower.Contains("שלום") || lower.Contains("בוקר") || lower.Contains("ערב") || lower.Contains("hello") || lower.Contains("hi"))
            {
                reply = isHebrew
                    ? "הכל מצוין, תודה ששאלת. אני העוזר החכם של ShadowNet. אפשר לשאול אותי איך ההצפנה עובדת, איך מסתירים סוד בתמונה, או להדביק כאן הודעה חשודה לבדיקה."
                    : "Doing great. I am the ShadowNet AI Assistant. Ask me how AES-256-GCM encryption works, how to hide secrets in images, or paste a message to check its safety.";
            }
            else if (lower.Contains("מי אתה") || lower.Contains("מה זה") || lower.Contains("יחודי") || lower.Contains("ייחודי"))
            {
                reply = isHebrew
                    ? "אני העוזר של ShadowNet, מערכת מסרונים מאובטחת עם הצפנת AES-256-GCM, תרגום אוטומטי לכל שפה, הודעות שנמחקות אחרי קריאה, הסתרת מידע בתמונות ונעילת חירום מהירה."
                    : "I am the ShadowNet assistant, built into a secure messaging platform featuring AES-256-GCM encryption, auto-translation, burn-on-read timers, and image steganography.";
            }
            else
            {
                reply = isHebrew
                    ? "אני כאן לעזור. אפשר לשאול אותי על הצפנת AES-256-GCM, תרגום אוטומטי, תמונות Stego, השמדה עצמית או לשלוח לי הודעה לבדיקת אבטחה."
                    : "ShadowNet AI Assistant ready. Ask me about AES-256-GCM encryption, Stego images, Burn on Read timers, or paste a suspicious message for a quick security check.";
            }

            return Results.Ok(new { success = true, reply, liveAi = false });
        }).RequireRateLimiting("auth");
    }

    // בדיקת בטיחות הודעה מול בינה מלאכותית עם פלט JSON שנכנס ללוגיקת החסימה בשרת
    private static async Task<(bool IsToxic, string Category)> CheckMessageSafetyAsync(string text, HttpClient sharedHttp)
    {
        string? geminiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (string.IsNullOrWhiteSpace(geminiKey) || text.Length < 4)
        {
            return (false, "safe");
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            string endpoint = "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent";
            var payload = new
            {
                generationConfig = new { responseMimeType = "application/json" },
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[]
                        {
                            new
                            {
                                text = "Classify this chat message for severe hate speech, violent threats, or credential phishing. Normal casual chat in Hebrew or English is safe. Return JSON only with keys isToxic (boolean) and category (string).\nMessage: " + text
                            }
                        }
                    }
                }
            };

            string jsonBody = System.Text.Json.JsonSerializer.Serialize(payload);
            using var reqMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            reqMsg.Headers.Add("x-goog-api-key", geminiKey);
            reqMsg.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");

            using var resp = await sharedHttp.SendAsync(reqMsg, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, "safe");
            }

            string respStr = await resp.Content.ReadAsStringAsync(cts.Token);
            using var outerDoc = System.Text.Json.JsonDocument.Parse(respStr);
            string? modelJson = outerDoc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString();

            if (string.IsNullOrWhiteSpace(modelJson))
            {
                return (false, "safe");
            }

            using var resultDoc = System.Text.Json.JsonDocument.Parse(modelJson);
            bool isToxic = resultDoc.RootElement.TryGetProperty("isToxic", out var toxEl) && toxEl.ValueKind == System.Text.Json.JsonValueKind.True;
            string category = resultDoc.RootElement.TryGetProperty("category", out var catEl) ? (catEl.GetString() ?? "flagged") : "flagged";
            return (isToxic, category);
        }
        catch
        {
            return (false, "safe");
        }
    }
}
