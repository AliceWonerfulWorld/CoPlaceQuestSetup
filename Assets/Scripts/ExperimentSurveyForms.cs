using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
#if UNITY_EDITOR || UNITY_STANDALONE_OSX
using Net.Codecrete.QrCodeGenerator;
#endif
using UnityEngine;

[Serializable]
public sealed class ExperimentSurveyForms
{
    [Serializable]
    public sealed class Form
    {
        public string url, participantEntry, districtEntry, trialEntry, pilotValue, mainValue, firstValue, secondValue;

        internal string Build(string participant, string district, int trial)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.Host != "docs.google.com" || !uri.IsDefaultPort || uri.UserInfo != "" ||
                !uri.AbsolutePath.StartsWith("/forms/", StringComparison.Ordinal) ||
                !uri.AbsolutePath.EndsWith("/viewform", StringComparison.Ordinal) || uri.Fragment != "")
                throw new InvalidDataException("Google Forms の回答者用URLを設定してください");
            string districtValue = district == "Pilot" ? pilotValue : mainValue;
            string trialValue = trial == 1 ? firstValue : secondValue;
            bool includeTrial = trial != 0 && !string.IsNullOrWhiteSpace(trialEntry);
            var keys = !includeTrial ? new[] { participantEntry, districtEntry } :
                new[] { participantEntry, districtEntry, trialEntry };
            if (keys.Any(key => !Regex.IsMatch(key ?? "", "^entry\\.[0-9]+$")) ||
                keys.Distinct().Count() != keys.Length || string.IsNullOrWhiteSpace(districtValue) ||
                (includeTrial && string.IsNullOrWhiteSpace(trialValue)))
                throw new InvalidDataException("事前入力の項目IDと選択肢の値を確認してください");
            var values = new[] { participant, districtValue, trialValue };
            var builder = new UriBuilder(uri) {
                Query = "usp=pp_url&" + string.Join("&", keys.Select((key, index) => key + "=" + Uri.EscapeDataString(values[index])))
            };
            return builder.Uri.AbsoluteUri;
        }
    }

    public Form before, afterFirst, afterSecond, exit;
    internal Form For(int stage)
    {
        if ((stage == 1 || stage == 2) && afterFirst != null && afterSecond != null &&
            Uri.TryCreate(afterFirst.url, UriKind.Absolute, out var first) &&
            Uri.TryCreate(afterSecond.url, UriKind.Absolute, out var second) &&
            first.GetLeftPart(UriPartial.Path) == second.GetLeftPart(UriPartial.Path) &&
            (string.IsNullOrWhiteSpace(afterFirst.trialEntry) || string.IsNullOrWhiteSpace(afterSecond.trialEntry)))
            throw new InvalidDataException("同じフォームを使う場合は試行順を事前入力してください");
        return stage == 0 ? before : stage == 1 ? afterFirst : stage == 2 ? afterSecond : exit;
    }
    internal static string PathFor(string root) => Path.Combine(root, "questionnaire-forms.json");

    internal static Texture2D Render(string url, int displaySize)
    {
#if UNITY_EDITOR || UNITY_STANDALONE_OSX
        var qr = QrCode.EncodeText(url, QrCode.Ecc.Medium);
        const int margin = 4;
        int modules = qr.Size + 2 * margin;
        int scale = Math.Max(1, displaySize / modules);
        int size = modules * scale;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        var black = new Color32(0, 0, 0, 255);
        var white = new Color32(255, 255, 255, 255);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int moduleX = x / scale - margin;
                int moduleY = (size - 1 - y) / scale - margin;
                pixels[y * size + x] = moduleX >= 0 && moduleX < qr.Size &&
                    moduleY >= 0 && moduleY < qr.Size && qr.GetModule(moduleX, moduleY) ? black : white;
            }
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
#else
        throw new PlatformNotSupportedException();
#endif
    }
}
