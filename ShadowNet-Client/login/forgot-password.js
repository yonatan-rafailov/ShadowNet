// כתובת השרת
const API_BASE = (window.location.port === '5000') ? window.location.origin : 'http://localhost:5000';

let pendingResetEmail = ""; // האימייל שעבורו מאפסים
let verifiedResetCode = ""; // הקוד שאומת

// הצגת הודעת סטטוס בדף
function showMessage(text, isError = false) {
    // אלמנט תיבת ההודעה בדף
    const msgEl = document.getElementById("status-message");
    if (msgEl) {
        // שתילת הטקסט של ההודעה
        msgEl.innerText = text;
        // עיצוב בצבע אדום לשגיאה או ירוק להצלחה
        msgEl.className = "status-msg " + (isError ? "status-error" : "status-success");
        // הצגת התיבה על המסך
        msgEl.style.display = "block";
    }
}

// בדיקת תקינות אימייל בזמן אמת שלב 1
function liveValidateResetEmail(force = false) {
    // שדה קלט האימייל
    const el = document.getElementById("reset-email");
    // אלמנט הודעת השגיאה
    const err = document.getElementById("reset-email-error");
    // קריאת הערך ללא רווחים
    const val = el.value.trim();

    // אם השדה ריק
    if (!val) {
        // אכיפת מילוי השדה בעת לחיצה
        if (force) { setFieldError(el, err, "Please enter your email address"); return false; }
        // ניקוי סימון שגיאה
        clearField(el, err); return true;
    }

    // בדיקת מבנה האימייל מול פונקציית האימות
    const check = isValidEmail(val);
    // אם המבנה אינו חוקי מציגים שגיאה
    if (!check.ok) {
        setFieldError(el, err, check.msg);
        return false;
    }
    // סימון ירוק ותקין
    setFieldOk(el, err);
    return true;
}

// בדיקת תקינות סיסמה חדשה בזמן אמת שלב 3
function liveValidateNewPassword(force = false) {
    // שדה הסיסמה החדשה
    const el = document.getElementById("new-password");
    // אלמנט הודעת השגיאה מתחת לשדה
    const err = document.getElementById("new-password-error");
    // מעטפת סרגל חוזק הסיסמה
    const wrap = document.getElementById("pass-strength-wrap");
    // פס המילוי של חוזק הסיסמה
    const fill = document.getElementById("pass-strength-fill");
    // כיתוב רמת חוזק הסיסמה
    const hint = document.getElementById("pass-hint");
    // קריאת הערך שהמשתמש הקליד
    const val = el.value;

    // אם השדה ריק
    if (!val) {
        // הסתרת סרגל החוזק
        wrap.style.display = 'none';
        // אכיפת מילוי השדה
        if (force) { setFieldError(el, err, "Password is required"); return false; }
        // ניקוי שגיאה
        clearField(el, err); return true;
    }

    // בדיקת חוקי חוזק הסיסמה
    const check = validatePasswordRules(val);
    // אם הסיסמה אינה עומדת בדרישות
    if (!check.ok) {
        // הסתרת סרגל החוזק
        wrap.style.display = 'none';
        // הצגת הודעת השגיאה
        setFieldError(el, err, check.msg);
        return false;
    }

    // הצגת סרגל החוזק
    wrap.style.display = 'block';
    // עדכון רוחב פס המילוי לפי הציון
    fill.style.width = (check.score / 5 * 100) + '%';
    // עדכון צבע הסרגל
    fill.style.background = check.strength.color;
    // עדכון תווית החוזק
    hint.innerText = check.strength.label;
    // עדכון צבע התווית
    hint.style.color = check.strength.color;

    // סימון ירוק ותקין
    setFieldOk(el, err);
    // בדיקת התאמת שדה אישור הסיסמה
    liveValidateConfirmPassword();
    return true;
}

// בדיקת התאמת אישור סיסמה חדשה (שלב 3)
function liveValidateConfirmPassword(force = false) {
    const el = document.getElementById("confirm-password");
    const err = document.getElementById("confirm-password-error");
    const passVal = document.getElementById("new-password").value;
    const val = el.value;

    if (!val) {
        if (force) { setFieldError(el, err, "Please confirm your password"); return false; }
        clearField(el, err); return true;
    }
    if (val !== passVal) {
        setFieldError(el, err, "Passwords do not match");
        return false;
    }
    setFieldOk(el, err);
    return true;
}

// שלב 1: שליחת קוד אימות לאיפוס סיסמה
async function handleSendResetCode(event) {
    event.preventDefault();

    if (!liveValidateResetEmail(true)) {
        return false;
    }

    const email = document.getElementById("reset-email").value.trim();
    const btn = document.getElementById("send-code-btn");

    btn.disabled = true;
    btn.innerText = "Sending code...";

    try {
        const response = await fetch(`${API_BASE}/api/auth/reset-send-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: email })
        });

        const data = await response.json();

        if (response.ok && data.success) {
            pendingResetEmail = email;
            document.getElementById("reset-target-email-display").innerText = email;
            document.getElementById("reset-form-step1").style.display = "none";
            document.getElementById("reset-form-step2").style.display = "block";
            document.getElementById("reset-subtitle").innerText = "Enter the 6-digit code sent to your email";
            showMessage("✓ Verification code sent! Check your email inbox.", false);

            setupResetOtpBoxes("reset-otp-boxes", () => {
                document.getElementById("reset-otp-submit-btn").focus();
            });
            startResetOtpCountdown();
        } else {
            showMessage("✗ " + (data.message || "Error sending verification code."), true);
            btn.disabled = false;
            btn.innerText = "Send Verification Code";
        }
    } catch (err) {
        console.error(err);
        showMessage("✗ Connection error: " + err.message, true);
        btn.disabled = false;
        btn.innerText = "Send Verification Code";
    }

    return false;
}

// שלב 2: אימות קוד האיפוס בלבד
async function handleVerifyResetCode(event) {
    event.preventDefault();

    const code = getResetEnteredOtp("reset-otp-boxes");
    const btn = document.getElementById("reset-otp-submit-btn");

    if (!code || code.length !== 6) {
        showMessage("Please enter all 6 digits.", true);
        return false;
    }

    btn.disabled = true;
    btn.innerText = "Verifying code...";

    try {
        const response = await fetch(`${API_BASE}/api/auth/verify-reset-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingResetEmail, code: code })
        });

        const data = await response.json();

        if (response.ok && data.success) {
            verifiedResetCode = code;
            if (resetOtpTimerInterval) clearInterval(resetOtpTimerInterval);

            document.getElementById("reset-form-step2").style.display = "none";
            document.getElementById("reset-form-step3").style.display = "block";
            document.getElementById("reset-subtitle").innerText = "Create your new password below";
            showMessage("✓ Code verified successfully! Now choose your new password.", false);
            setTimeout(() => document.getElementById("new-password").focus(), 100);
        } else {
            showMessage("✗ " + (data.message || "Invalid or expired code. Please try again."), true);
            btn.disabled = false;
            btn.innerText = "Verify Code";
        }
    } catch (err) {
        console.error(err);
        showMessage("✗ Connection error: " + err.message, true);
        btn.disabled = false;
        btn.innerText = "Verify Code";
    }

    return false;
}

// שלב 3: שמירת סיסמה חדשה במסד הנתונים
async function handleSetNewPassword(event) {
    event.preventDefault();

    const passOk = liveValidateNewPassword(true);
    const confirmOk = liveValidateConfirmPassword(true);
    if (!passOk || !confirmOk) {
        showMessage("Please fix the highlighted errors above.", true);
        return false;
    }

    const pass = document.getElementById("new-password").value;
    const btn = document.getElementById("reset-submit-btn");

    btn.disabled = true;
    btn.innerText = "Updating password...";

    try {
        const response = await fetch(`${API_BASE}/api/auth/reset-password`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                email: pendingResetEmail,
                code: verifiedResetCode,
                newPassword: pass
            })
        });

        const data = await response.json();

        if (response.ok && data.success) {
            showMessage("✓ Password updated successfully! Redirecting to login...", false);
            setTimeout(() => {
                window.location.href = "login.html";
            }, 1400);
        } else {
            showMessage("✗ " + (data.message || "Error updating password."), true);
            btn.disabled = false;
            btn.innerText = "Update Password & Login";
        }
    } catch (err) {
        console.error(err);
        showMessage("✗ Connection error: " + err.message, true);
        btn.disabled = false;
        btn.innerText = "Update Password & Login";
    }

    return false;
}

// ניהול טיימר ספירה לאחור של חמש דקות עבור קוד האיפוס
let resetOtpTimerSeconds = 300;
let resetOtpTimerInterval = null;

function startResetOtpCountdown() {
    if (resetOtpTimerInterval) clearInterval(resetOtpTimerInterval);
    // איפוס הטיימר לשלוש מאות שניות
    resetOtpTimerSeconds = 300;
    updateResetOtpTimerDisplay();

    const timerBox = document.getElementById("reset-otp-timer-box");
    if (timerBox) timerBox.className = "otp-timer-box";
    setResetOtpInputsDisabled(false);

    resetOtpTimerInterval = setInterval(() => {
        resetOtpTimerSeconds--;
        updateResetOtpTimerDisplay();

        if (resetOtpTimerSeconds <= 60 && resetOtpTimerSeconds > 0 && timerBox) {
            timerBox.classList.add("timer-warning");
        }

        if (resetOtpTimerSeconds <= 0) {
            clearInterval(resetOtpTimerInterval);
            resetOtpTimerInterval = null;
            if (timerBox) {
                timerBox.classList.remove("timer-warning");
                timerBox.classList.add("timer-expired");
            }
            setResetOtpInputsDisabled(true);
            showMessage("⚠️ Verification code expired. Please click 'Resend code'.", true);
        }
    }, 1000);
}

function updateResetOtpTimerDisplay() {
    const countdownEl = document.getElementById("reset-otp-timer-countdown");
    if (!countdownEl) return;
    const mins = Math.floor(Math.max(0, resetOtpTimerSeconds) / 60);
    const secs = Math.max(0, resetOtpTimerSeconds) % 60;
    countdownEl.innerText = `${mins.toString().padStart(2, '0')}:${secs.toString().padStart(2, '0')}`;
}

function setResetOtpInputsDisabled(disabled) {
    const digits = document.querySelectorAll("#reset-otp-boxes .otp-box-digit");
    digits.forEach(d => d.disabled = disabled);
    const btn = document.getElementById("reset-otp-submit-btn");
    if (btn) btn.disabled = disabled;
}

// אתחול 6 קוביות הקוד
function setupResetOtpBoxes(containerId, onCompleteCallback) {
    const container = document.getElementById(containerId);
    if (!container) return;
    const inputs = container.querySelectorAll(".otp-box-digit");

    inputs.forEach((input, index) => {
        input.value = "";
        input.classList.remove("filled");
        input.disabled = false;

        input.oninput = () => {
            const val = input.value.replace(/[^0-9]/g, "");
            input.value = val ? val[val.length - 1] : "";
            if (input.value) {
                input.classList.add("filled");
                if (index < inputs.length - 1) inputs[index + 1].focus();
            } else {
                input.classList.remove("filled");
            }
            const fullCode = getResetEnteredOtp(containerId);
            if (fullCode.length === 6 && onCompleteCallback) onCompleteCallback(fullCode);
        };

        input.onkeydown = (e) => {
            if (e.key === "Backspace") {
                if (!input.value && index > 0) {
                    inputs[index - 1].value = "";
                    inputs[index - 1].classList.remove("filled");
                    inputs[index - 1].focus();
                } else {
                    input.value = "";
                    input.classList.remove("filled");
                }
            } else if (e.key === "ArrowLeft" && index > 0) {
                inputs[index - 1].focus();
            } else if (e.key === "ArrowRight" && index < inputs.length - 1) {
                inputs[index + 1].focus();
            }
        };

        input.onpaste = (e) => {
            e.preventDefault();
            const pasteData = (e.clipboardData || window.clipboardData).getData("text").replace(/[^0-9]/g, "");
            if (pasteData) {
                inputs.forEach((box, idx) => {
                    box.value = idx < pasteData.length ? pasteData[idx] : "";
                    box.classList.toggle("filled", !!box.value);
                });
                const nextFocus = Math.min(pasteData.length, inputs.length - 1);
                inputs[nextFocus].focus();
                const fullCode = getResetEnteredOtp(containerId);
                if (fullCode.length === 6 && onCompleteCallback) onCompleteCallback(fullCode);
            }
        };
    });

    setTimeout(() => inputs[0].focus(), 100);
}

function getResetEnteredOtp(containerId) {
    const container = document.getElementById(containerId);
    if (!container) return "";
    let code = "";
    container.querySelectorAll(".otp-box-digit").forEach(inp => code += inp.value);
    return code;
}

// חזרה לשלב 1 (הזנת אימייל)
function backToResetStep1() {
    if (resetOtpTimerInterval) clearInterval(resetOtpTimerInterval);
    document.getElementById("reset-form-step2").style.display = "none";
    document.getElementById("reset-form-step1").style.display = "block";
    document.getElementById("reset-subtitle").innerText = "Enter your email to receive a verification code";
    const btn = document.getElementById("send-code-btn");
    btn.disabled = false;
    btn.innerText = "Send Verification Code";
    const msgEl = document.getElementById("status-message");
    if (msgEl) msgEl.style.display = "none";
}

// שליחת קוד חוזרת
async function resendResetOtpCode() {
    const resendBtn = document.getElementById("reset-resend-code-btn");
    resendBtn.disabled = true;
    resendBtn.innerText = "Sending...";

    try {
        const response = await fetch(`${API_BASE}/api/auth/resend-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingResetEmail, purpose: 'reset' })
        });
        const data = await response.json();
        if (response.ok && data.success) {
            showMessage("✓ A new verification code was sent to your email!", false);
            startResetOtpCountdown();
            setupResetOtpBoxes("reset-otp-boxes");
        } else {
            showMessage("✗ " + (data.message || "Error resending code."), true);
        }
    } catch (err) {
        showMessage("✗ Connection error: " + err.message, true);
    }

    setTimeout(() => {
        resendBtn.disabled = false;
        resendBtn.innerText = "Resend code";
    }, 5000);
}
