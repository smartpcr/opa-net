# Differential policy (A6): strings are indexed by Unicode code point, not UTF-16 unit or byte.
package diff.strings

s := "h\u00e9llo \ud83d\ude00 w\u00f6rld"

count_code_points := count(s)

substring_after_emoji := substring(s, 6, 3)

substring_emoji_only := substring(s, 6, 1)

substring_to_end := substring(s, 8, -1)

indexof_after_emoji := indexof(s, "w")

indexof_n_l := indexof_n(s, "l")

upper_case := upper(s)

split_on_emoji := split(s, "\ud83d\ude00")

trim_emoji := trim("\ud83d\ude00x\ud83d\ude00", "\ud83d\ude00")

combining_count := count("e\u0301")

replace_emoji := replace(s, "\ud83d\ude00", ":)")

concat_parts := concat("|", ["\u00e9", "\ud83d\ude00", "z"])

sprintf_unicode := sprintf("%s=%d", [s, count(s)])

strings_reverse := strings.reverse("a\ud83d\ude00b")

startswith_emoji := startswith("\ud83d\ude00x", "\ud83d\ude00")
