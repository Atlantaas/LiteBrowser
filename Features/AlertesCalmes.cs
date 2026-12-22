// v5.0.3 : les alertes « X est en live » et les alertes de match ne coupent plus une Bulle Focus ni une pause prière.
// Pendant ces moments, elles sont mises de côté ; à la fin, UNE seule notification regroupe le match (relu : pas commencé,
// commencé à HH:mm, ou oublié s'il est fini) et les chaînes encore en direct. La nuit (couvre-feu), rien n'est gardé.
// Textes : LiteCore.AlertesRetenues (Features/Couvrefeu.Logique.cs, testé par tests/Tests.csproj).
using System;
using System.Collections.Generic;
using System.Linq;
using LiteCore;

partial class BrowserForm
{
    readonly List<(string Id, string Name, string Reason)> heldLives = new();
    (string Id, string Title, string Reason) heldMatch;

    /// Moment où l'on ne dérange pas : Bulle Focus en cours, pause prière ou couvre-feu (la nuit, rien ne sonne).
    bool QuietNow => FocusOn || PrayerPaused || CurfewApplies;

    /// Raison du moment calme, gardée avec l'alerte pour dire la vérité à la sortie (« pendant ta prière »).
    string QuietReason => FocusOn ? AlertesRetenues.Focus : PrayerPaused ? AlertesRetenues.Priere : null;

    /// Alerte de match pendant un moment calme : la nuit, elle est simplement oubliée ; pendant Focus ou la prière, la dernière est gardée
    /// (son id seulement : le texte est refait à la sortie, jamais un « dans 10 min » périmé).
    void HoldMatch(string title, string body, string id)
    {
        if (CurfewApplies || string.IsNullOrEmpty(id)) return;
        heldMatch = (id, title, QuietReason);
    }

    /// Garde une alerte de live pour plus tard (une fois par chaîne). La nuit, elle est oubliée comme celle d'un match.
    void HoldLive(string id, string name)
    {
        if (CurfewApplies) return;
        if (!heldLives.Any(x => x.Id == id)) heldLives.Add((id, name, QuietReason));
    }

    /// Le couvre-feu commence : ce qui était gardé est jeté sans notification (rien ne sonne la nuit, rien ne ressort à 4 h).
    void DropHeldAlerts()
    {
        heldMatch = default;
        heldLives.Clear();
    }

    /// Fin du moment calme : une seule notification pour le match retenu et les chaînes encore en direct.
    /// Le clic ouvre le match s'il y en a un, sinon les lives.
    void FlushHeldLives()
    {
        if (QuietNow || heldMatch.Id == null && heldLives.Count == 0) return;
        var (mid, mtitle, mreason) = heldMatch;
        heldMatch = default;
        var still = heldLives.Where(x => liveStatus.TryGetValue(x.Id, out var s) && s.Live == true).ToList();
        var reasons = heldLives.Select(x => x.Reason).ToList();
        heldLives.Clear();

        string matchTitle = null, matchInfo = null;
        if (mid != null)
        {
            reasons.Add(mreason);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            M8Match match = null;
            try { match = m8?.Current(nowMs).FirstOrDefault(m => m.Id == mid); } catch { }
            matchTitle = AlertesRetenues.MatchTitle(match, mtitle, nowMs, TimeZoneInfo.Local);
            if (matchTitle != null) matchInfo = AlertesRetenues.MatchInfo(match);
        }
        var (title, body) = AlertesRetenues.Compose(matchTitle, matchInfo, still.Select(x => x.Name).ToList(), AlertesRetenues.During(reasons));
        if (title == null) return;
        if (matchTitle != null) Notify(title, body, () => _ = WatchMatch(mid));
        else
        {
            var ids = still.Select(x => x.Id).ToList();
            Notify(title, body, () => OpenMulti(ids, chat: ids.Count == 1));
        }
    }
}
