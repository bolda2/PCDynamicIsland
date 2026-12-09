# -*- coding: utf-8 -*-
"""Video 2: every feature in under three minutes. The timeline is a list of clips on a 120 bpm grid (every duration is a multiple of half a
second, so every cut lands on a beat and the music can follow it). A clip is either a stretch of the island's own recording (A = the first
tour, B = the second one with the new goal replays and the live network card), played at the speed that fits, or an explainer: an animation
drawn by compose4.py for a feature that lives outside the island (the RGB keyboard, the game wheel, the match room, ...).

CLIPS rows:  name, rec, scene, start inside the scene, source seconds, output seconds, chapter, title, subtitle, music family, flags
  flags: "" or "wide" / "wide2" (a second island beside the pill: stand further back) or "x:<explainer>" for an explainer clip.
"""

import math

BPM = 120
BEAT = 60.0 / BPM

# chapter: tag, colour A (B,G,R), colour B, music palette
CHAPTERS = [
    ("الجزيرة",          (120, 60, 200), (216, 90, 60),  "intro"),
    ("الموسيقى والشكل",  (216, 43, 120), (150, 40, 200), "piano"),
    ("الماتشات لايف",    (60, 190, 90),  (40, 120, 20),  "marimba"),
    ("جهازك تحت عينك",   (255, 140, 40), (200, 70, 30),  "pluck"),
    ("يومك",             (60, 190, 240), (40, 90, 200),  "warm"),
    ("ذكاء وأمان",       (230, 190, 110), (170, 70, 120), "mystic"),
    ("ألعابك",           (80, 110, 255), (200, 60, 120), "arcade"),
    ("الإضاءة RGB",      (255, 80, 200), (60, 200, 255), "glass"),
    ("تفاصيل صغيرة",     (120, 220, 200), (60, 150, 140), "play"),
    ("",                 (120, 80, 160), (60, 40, 110),  "outro"),
]

C = []


def clip(name, rec, scene, s0, sd, d, ch, title, sub, flags=""):
    if sd > 0 and sd / d > 2.4:
        d = math.ceil(sd / 2.4 * 2) / 2
    C.append((name, rec, scene, s0, sd, d, ch, title, sub, flags))


# ---- 0. the island
clip("rest", "A", "rest", 0.0, 4.0, 3.5, 0, "جزيرة ديناميك", "لويندوز · ببلاش · كل حاجة في مكان واحد")
# ---- 1. music and looks
clip("track", "A", "track", 0.6, 3.2, 2.0, 1, "أغنية Spotify بتنزل بهدوء", "الغلاف والاسم من غير ما تفتح البرنامج")
clip("player", "A", "player", 0.4, 3.0, 2.0, 1, "كنترول كامل لـ Spotify", "تشغيل وتأجيل وتقديم، من غير تسجيل دخول")
clip("upnext", "-", "-", 0, 0, 2.0, 1, "الأغنية الجاية من Spotify", "قرّب الماوس وشوف إيه الجاية، وضغطة تنطّ لها", "x:upnext")
clip("volume", "A", "volume", 0.0, 3.0, 1.5, 1, "الصوت دايرة بتتملّي", "تشوف المستوى من غير ما تفتح حاجة")
clip("split", "A", "split", 0.5, 5.5, 2.5, 1, "جزيرتين مع بعض", "الأغنية جنب الماتش، والجول بالاسم", "wide")
# ---- 2. football
clip("prematch", "A", "prematch", 0.8, 5.5, 2.5, 2, "قبل الماتش بربع ساعة", "عدّاد والتشكيل وآخر 5 نتايج")
clip("kickoff", "A", "kickoff", 0.3, 3.0, 1.5, 2, "صفّارة البداية", "كارت صغير بيجي ويمشي")
clip("danger", "A", "danger", 0.2, 3.2, 1.5, 2, "ركنية… الجزيرة بتنبض", "تنبيه قبل الخطر: ركنية أو حرة أو جزاء")
clip("goal", "A", "goal", 0.2, 4.0, 2.0, 2, "جووون… قبل الشاشة", "بيجيلك من تحليل الماتش نفسه، أسرع من النتيجة")
clip("replay", "A", "replay", 1.5, 9.0, 4.0, 2, "إعادة الجول بالتفصيل", "التمريرات واحدة واحدة، والحارس رمى فين، والكورة دخلت فين")
clip("x-pen", "B", "x-pen", 0.5, 7.5, 3.5, 2, "ضربة جزاء… بحركتها", "المنطقة تنوّر، اللاعب يرجع ويجري، والحارس مستني")
clip("x-fk", "B", "x-fk", 0.5, 7.0, 3.0, 2, "ضربة حرة… والحيطة", "تسعة متر من الكورة، والكورة فوق الحيطة")
clip("x-corner", "B", "x-corner", 0.5, 7.0, 3.0, 2, "ركنية… والعلم", "الكورة من الراية لحد الراس")
clip("x-throw", "B", "x-throw", 0.5, 6.0, 2.5, 2, "ورمية تماس وهجمة مرتدة", "وكل جول ليه علامة وسطر يحكي إزاي جه")
clip("yellow", "A", "yellow", 0.2, 3.0, 1.5, 2, "كارت أصفر", "الاسم والدقيقة")
clip("red", "A", "red", 0.2, 3.0, 1.5, 2, "كارت أحمر", "زي الحكم بالظبط")
clip("var", "A", "var", 0.2, 3.5, 1.5, 2, "الفار لغى الجول!", "الجول بيتشال من النتيجة قدامك")
clip("shootout", "A", "shootout", 0.5, 4.5, 2.0, 2, "ركلات الترجيح", "دايرة خضرا للجول وحمرا للضايعة")
clip("shotmap", "A", "shotmap", 0.5, 4.5, 2.0, 2, "خريطة التسديدات", "كل تسديدة اتسدّدت منين ومين سجّل")
clip("table", "A", "table", 0.5, 5.0, 2.0, 2, "الترتيب لايف", "بيتحرك مع كل جول، وبالأسهم")
clip("derby", "A", "derby", 0.5, 4.5, 2.0, 2, "يوم الديربي", "الماتشات الكبيرة ليها كارت لوحدها")
clip("fulltime", "A", "fulltime", 0.5, 6.0, 2.5, 2, "صفّارة النهاية", "إحصائيات الماتش ونجم الماتش")
clip("room", "-", "-", 0, 0, 2.5, 2, "غرفة الماتشات", "كل ماتشات اللحظة على الشاشة التانية", "x:room")
clip("predict", "-", "-", 0, 0, 2.0, 2, "توقّع النتيجة", "اختار قبل الماتش وشوف إنت صح ولا لأ", "x:predict")
# ---- 3. the PC
clip("battery", "A", "battery", 0.5, 3.5, 2.0, 3, "الشحن", "نسبة البطارية والموجة اللي بتتحرك")
clip("battery-low", "A", "battery-low", 0.5, 3.0, 1.5, 3, "البطارية على الآخر", "بينبّهك قبل ما الجهاز يطفي")
clip("x-network", "B", "x-network", 0.3, 6.0, 3.0, 3, "سرعة النت… لايف ودقيقة", "أرقام لحظية بدقة، وبالميجابت زي باقة النت")
clip("hog", "A", "hog", 0.5, 5.0, 2.0, 3, "مين بياكل النت؟", "بيقولك مين وبأي سرعة والبينج")
clip("hog-paused", "A", "hog-paused", 0.5, 4.0, 1.5, 3, "وقّفه لحد ما تخلّص", "ويكمّل لوحده لما تقفل اللعبة")
clip("system", "A", "system", 0.5, 3.5, 1.5, 3, "المعالج والرامات", "الأرقام قدامك على طول")
clip("gpu", "A", "gpu", 0.3, 3.5, 1.5, 3, "كارت الشاشة", "الحِمل والفيديو ميموري")
clip("thermal", "A", "thermal", 0.3, 4.5, 2.0, 3, "الحرارة", "المعالج والكارت، ولون بيحذّرك")
clip("privacy", "A", "privacy", 0.5, 3.5, 1.5, 3, "الميكروفون شغّال؟", "تعرف أنهي برنامج بيسمعك")
clip("headset", "A", "headset", 0.5, 4.0, 1.5, 3, "السماعة والماوس", "بطارياتهم في دواير")
clip("brightness", "A", "brightness", 0.5, 3.5, 1.5, 3, "سطوع الشاشة", "بالأزرار من الجزيرة")
clip("control", "A", "control", 0.5, 5.5, 2.5, 3, "مركز التحكم", "واي فاي · بلوتوث · صوت · سطوع في كارت")
clip("doctor", "-", "-", 0, 0, 2.0, 3, "دكتور الجهاز", "رامات ومساحة وحرارة، ويقولك تعمل إيه", "x:doctor")
clip("downloads", "-", "-", 0, 0, 1.5, 3, "التحميل خلّص", "افتح الملف أو اسحبه من الجزيرة", "x:downloads")
# ---- 4. your day
clip("message", "A", "message", 0.5, 4.5, 2.0, 4, "رسايلك بتنزل بهدوء", "من غير ما تقطع اللي في إيدك")
clip("clipboard", "A", "clipboard", 0.5, 4.5, 2.0, 4, "اللي نسخته", "اتفرّج عليه واكبّسه تاني")
clip("calendar", "A", "calendar", 0.5, 5.0, 2.0, 4, "اجتماعك الجاي", "بتدوس Join وتدخل")
clip("focus", "A", "focus", 0.5, 5.0, 2.0, 4, "وقت التركيز", "بومودورو بعدّاد ودايرة")
clip("garden", "A", "garden", 0.5, 5.0, 2.0, 4, "جنينة التركيز", "نخلة بتكبر مع كل جلسة")
clip("timer", "A", "timer", 0.3, 3.5, 1.5, 4, "تايمر سريع", "دقيقة زيادة بضغطة")
clip("shelf", "A", "shelf", 0.5, 4.0, 1.5, 4, "رف الملفات", "اسحب الملف وسيبه لحد ما تحتاجه")
clip("history", "A", "history", 0.5, 4.0, 1.5, 4, "سجلّ الإشعارات", "كل اللي فاتك في مكان")
clip("weather", "A", "weather", 0.5, 5.0, 2.0, 4, "الطقس", "أيقونات متحركة على حسب الجو")
clip("rain", "A", "weather-rain", 0.5, 4.0, 1.5, 4, "وهتمطّر؟", "المطر بينزل على الجزيرة نفسها")
clip("note", "-", "-", 0, 0, 2.0, 4, "ملاحظة وتذكير", "Ctrl+Alt+N واكتب: «10 دقايق تمدّد»", "x:note")
clip("summary", "A", "summary", 0.5, 5.0, 2.0, 4, "ملخّص يومك", "كام ساعة وعلى إيه")
clip("cannon", "A", "cannon", 0.5, 5.0, 2.0, 4, "مدفع الإفطار", "وقت المغرب لمدينتك من غير إنترنت")
# ---- 5. smart and safe
clip("link", "A", "link", 0.5, 6.0, 2.5, 5, "آمن ولا لأ؟", "الرابط المزيّف بيتكشف حرف حرف")
clip("link-ok", "A", "link-ok", 0.5, 3.5, 1.5, 5, "وده رابط عادي", "بيقولك بهدوء")
clip("claude", "A", "claude", 0.5, 4.5, 2.0, 5, "Claude Code خلّص", "الجزيرة بتقولك لما يخلّص شغله")
clip("claude-wait", "A", "claude-wait", 0.5, 4.0, 1.5, 5, "وبيستأذنك", "من غير ما تبصّ على الشاشة")
clip("ask", "-", "-", 0, 0, 2.0, 5, "اسأل الذكاء الاصطناعي", "على جهازك أنت، من غير ما حاجة تتبعت", "x:ask")
clip("kbfix", "-", "-", 0, 0, 2.0, 5, "كتبت بالكيبورد الغلط؟", "Ctrl+Alt+K يصلّحها: «hgsghl» تبقى «السلام»", "x:kbfix")
clip("memory", "-", "-", 0, 0, 2.0, 5, "ذاكرة جهازك", "دوّر على أي ملف أو صفحة شفتها", "x:memory")
# ---- 6. games
clip("games", "-", "-", 0, 0, 2.0, 6, "ألعابك في الجزيرة", "صف تحت الأغنية، وضغطة واحدة تشغّل", "x:games")
clip("wheel", "-", "-", 0, 0, 2.0, 6, "عجلة الألعاب", "Ctrl+Alt+G: ستيم وإيبك وريوت وEA ويوبي", "x:wheel")
clip("mouse", "-", "-", 0, 0, 2.0, 6, "الماوس ميهربش", "اللعبة تملا الشاشة؟ الماوس يفضل عليها", "x:mouse")
clip("dash", "-", "-", 0, 0, 2.0, 6, "لوحة اللعبة", "الفريمات والحرارة على الشاشة التانية", "x:dash")
clip("epic", "-", "-", 0, 0, 1.5, 6, "ألعاب ببلاش على Epic", "كارت لما تتغيّر ألعاب الأسبوع", "x:epic")
clip("discord", "A", "discord", 0.5, 3.5, 1.5, 6, "ديسكورد", "مين بيتكلم في الروم")
clip("crash", "A", "crash", 0.5, 3.5, 1.5, 6, "لعبتك قفلت؟", "بيقولك ليه")
# ---- 7. lights
clip("rgb", "-", "-", 0, 0, 4.0, 7, "الكيبورد بيحتفل معاك", "الجول والكارت والجزاء على كيبورد وماوس وكيسة الجهاز", "x:rgb")
# ---- 8. little things
clip("compact", "A", "compact", 0.5, 6.0, 2.5, 8, "وهو مقفول… بيحكيلك", "ماتش لايف، ونقطة للميكروفون والكاميرا", "wide2")
clip("jelly", "A", "jelly", 0.2, 3.5, 1.5, 8, "بيتهزّ زي الجيلي", "وقوس قزح… حركات سرّية")
clip("galaxy", "A", "galaxy", 0.2, 3.5, 1.5, 8, "وبعدين يرجع هادي", "الحركات لحظات، والباقي هدوء")
clip("ball", "A", "ball", 0.3, 5.0, 2.0, 8, "بيتحوّل كورة وجرس", "وقت الجول ووقت التنبيه")
clip("positions", "-", "-", 0, 0, 2.5, 8, "في أي مكان على الشاشة", "فوق أو تحت، يمين أو شمال، بيتفتح ناحية الشاشة", "x:positions")
clip("settings", "-", "-", 0, 0, 2.0, 8, "إعداداتك في إيدك", "كل حاجة بتتقفل وتتفتح، وبروفايلات تبدّل بينها", "x:settings")
clip("update", "A", "update", 0.3, 3.5, 1.5, 8, "وبتتحدّث لوحدها", "إصدار جديد؟ بتجيبه وتعيد تشغيل نفسها")
# ---- the end
clip("end", "A", "end", 0.0, 2.0, 5.0, 9, "PC Dynamic Island", "ببلاش · مفتوح المصدر · لويندوز 10 و 11")

CLIPS = C

# clip -> (rec scene's chapter index is in the row); callouts: id, clip, from, to (seconds after the clip starts), anchor in the pill's units, side, text
CALLOUTS = [
    ("c01", "track",    0.3, 1.8, (45, 46),   "up",   "الغلاف واسم الأغنية"),
    ("c03", "player",   0.4, 1.9, (171, 107), "down", "تشغيل وتأجيل وتقديم"),
    ("c04", "prematch", 0.2, 1.1, (300, 28),  "up",   "عدّاد لحد الصفّارة"),
    ("c05", "prematch", 1.2, 2.4, (178, 200), "down", "التشكيل الأساسي"),
    ("c07", "goal",     0.7, 1.8, (160, 27),  "up",   "النتيجة بتتقلّب"),
    ("c09", "replay",   0.3, 1.2, (110, 98),  "up",   "اللي مرّر الكورة"),
    ("c11", "replay",   2.2, 3.1, (200, 178), "down", "الحارس بينط ناحية اليمين"),
    ("c12", "replay",   3.1, 3.9, (246, 158), "up",   "مكان الكورة في الشبكة"),
    ("c40", "x-pen",    1.1, 2.4, (190, 150), "down", "الحارس مستني على خط المرمى"),
    ("c41", "x-fk",     1.0, 2.2, (150, 150), "down", "الحيطة على تسعة متر"),
    ("c42", "x-corner", 0.5, 1.8, (230, 130), "down",   "الراية والكورة من الركنية"),
    ("c43", "x-throw",  1.6, 2.4, (90, 245),  "down", "وسطر يحكي الجول جه إزاي"),
    ("c17", "table",    0.8, 1.9, (215, 78),  "down", "السهم: طلع مركز بالجول"),
    ("c18", "fulltime", 0.4, 1.4, (178, 98),  "up",   "خط الماتش: مين سجّل وإمتى"),
    ("c44", "x-network", 1.0, 2.2, (110, 40), "up",   "رقم لحظي بالميجا"),
    ("c45", "x-network", 2.0, 2.9, (160, 62), "down", "وبالميجابت زي باقتك"),
    ("c20", "hog",      0.4, 1.5, (120, 48),  "up",   "البينج دلوقتي… وفي العادي"),
    ("c22", "control",  0.4, 1.1, (78, 36),   "up",   "واي فاي وبلوتوث"),
    ("c23", "control",  1.2, 1.8, (79, 103),  "down", "الصوت والسطوع"),
    ("c25", "calendar", 0.8, 1.8, (277, 31),  "up",   "بتدوس Join وتدخل"),
    ("c26", "garden",   0.6, 1.8, (320, 115), "up",   "نخلة بتكبر مع كل جلسة"),
    ("c27", "link",     0.5, 1.5, (135, 73),  "up",   "الحرفين rn بدل m… مزيّف"),
    ("c29", "cannon",   0.4, 1.8, (70, 109),  "down", "المدفع وقت المغرب"),
    ("c30", "compact",  0.5, 1.4, (110, 15),  "down", "نقطة الميكروفون والكاميرا"),
    ("c31", "compact",  1.5, 2.4, (205, 15),  "up",   "وماتش لايف في الجنب"),
    ("c32", "discord",  0.4, 1.3, (110, 45),  "down", "مين بيتكلم في الروم"),
]

TEXTS = {   # small texts used inside the explainers: id -> (text, colour, size)
    "t_goal": ("جول!", "#FFF2CE6B", 40), "t_card": ("كارت أصفر", "#FFFFD60A", 40), "t_pen": ("ضربة جزاء", "#FFFF6B6B", 40),
    "t_kb": ("الكيبورد", "#FFFFFFFF", 30), "t_mouse": ("الماوس", "#FFFFFFFF", 30), "t_pc": ("الجهاز", "#FFFFFFFF", 30),
    "t_hgs": ("hgsghl ugd;l", "#FFFF8A80", 44), "t_sal": ("السلام عليكم", "#FF7DF2A6", 52),
    "t_note_in": ("10m stretch", "#FFFFFFFF", 40), "t_note_out": ("بعد 10 دقايق: تمدّد", "#FF7DD3FF", 38),
    "t_ask_q": ("اشرحلي الـ VPN في سطرين", "#FFFFFFFF", 36), "t_ask_a": ("بيخبّي عنوانك ويشفّر الاتصال", "#FF7DF2A6", 36),
    "t_mem_q": ("فاتورة النت", "#FFFFFFFF", 40), "t_mem_1": ("فاتورة ديسمبر.pdf", "#FFFFFFFF", 32), "t_mem_2": ("صفحة الباقات", "#FFFFFFFF", 32),
    "t_lock": ("اللعبة هنا", "#FFFFFFFF", 30), "t_free": ("ببلاش", "#FF7DF2A6", 36), "t_ok": ("تمام", "#FFFFFFFF", 30),
    "t_pos1": ("فوق شمال", "#FFFFFFFF", 28), "t_pos2": ("فوق نص", "#FFFFFFFF", 28), "t_pos3": ("فوق يمين", "#FFFFFFFF", 28),
    "t_pos4": ("تحت شمال", "#FFFFFFFF", 28), "t_pos5": ("تحت نص", "#FFFFFFFF", 28), "t_pos6": ("تحت يمين", "#FFFFFFFF", 28),
    "t_ram": ("الرامات", "#FFFFFFFF", 30), "t_disk": ("المساحة", "#FFFFFFFF", 30), "t_temp": ("الحرارة", "#FFFFFFFF", 30),
    "t_set1": ("الطقس", "#FFFFFFFF", 30), "t_set2": ("كورة", "#FFFFFFFF", 30), "t_set3": ("إضاءة RGB", "#FFFFFFFF", 30), "t_set4": ("أصوات", "#FFFFFFFF", 30),
    "t_prof": ("بروفايل: شغل", "#FFFFFFFF", 30), "t_prof2": ("بروفايل: لعب", "#FFFFFFFF", 30),
    "t_spot": ("Spotify", "#FF1ED760", 30), "t_up_now": ("Neon Nights", "#FFFFFFFF", 34), "t_up_artist": ("Studio Session", "#FFC3CAD9", 26),
    "t_up_next": ("التالي: Midnight Drive", "#FFF2CE6B", 28), "t_up_new": ("Midnight Drive", "#FFFFFFFF", 34),
    "t_win": ("1", "#FFFFFFFF", 36), "t_x": ("X", "#FFFFFFFF", 36), "t_lose": ("2", "#FFFFFFFF", 36),
}

if __name__ == "__main__":
    import json, sys
    d = sum(c[5] for c in CLIPS)
    print(len(CLIPS), "clips,", round(d, 1), "s")
    with open("captions4.tsv", "w", encoding="utf-8") as f:
        for c in CLIPS:
            f.write(f"{c[0]}\t{c[7]}\t{c[8]}\n")
    with open("labels4.tsv", "w", encoding="utf-8") as f:
        for c in CALLOUTS:
            f.write(c[0] + chr(9) + c[6] + chr(9) + "#FFFFFFFF" + chr(9) + "28" + chr(10))
        for k, (t, col, sz) in TEXTS.items():
            f.write(k + chr(9) + t + chr(9) + col + chr(9) + str(sz) + chr(10))
        for i, ch in enumerate(CHAPTERS):
            if ch[0]:
                f.write(f"tag{i}" + chr(9) + ch[0] + chr(9) + "#FFE3CFA6" + chr(9) + "30" + chr(10))
        f.write("urlpill" + chr(9) + "github.com/bolda2/PCDynamicIsland" + chr(9) + "#FFE3CFA6" + chr(9) + "34" + chr(10))
    print("tables written")
