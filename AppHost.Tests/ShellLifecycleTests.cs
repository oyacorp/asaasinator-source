// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

/// <summary>
/// OS shell lifecycle regressions: Hit List navigation must go home (never
/// silently switch apps), redundant Hit List buttons are hidden in the OS
/// flavor while the taskbar Home stays, taskbar activation places the
/// selected instance on the current surface, interrupted hover peeks cannot
/// hide the focused app, and a failed mount leaves no zombie instance.
/// </summary>
public class ShellLifecycleTests
{
    private static string Shell()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) return File.ReadAllText(candidate).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("wwwroot/index.html");
    }

    [Fact]
    public void Os_flavor_hides_redundant_hit_list_buttons_but_keeps_taskbar_home()
    {
        string html = Shell();
        Assert.Contains("body.flavor-shell #stageHome", html);
        Assert.Contains("body.flavor-shell #shellFab", html);
        Assert.Contains("document.body.classList.toggle('flavor-shell'", html);
        Assert.DoesNotContain("flavor-shell #tbHome", html);
        Assert.Contains("id=\"tbHome\"", html);
    }

    [Fact]
    public void Stage_back_goes_to_hit_list_instead_of_switching_apps()
    {
        string html = Shell();
        // The old behavior (reopen the home-screen app, or focus the most
        // recent background instance) must be gone from the back handler.
        Assert.DoesNotContain("const previous=appInstances.list().find(i=>i.state==='background')", html);
        Assert.Contains("\"Hit List\" always goes to the Hit List", html);
        // The home-screen app still opens at startup (existing behavior kept).
        Assert.Contains("function bootHome()", html);
    }

    [Fact]
    public void Focus_places_the_instance_and_active_id_prefers_most_recent_visible()
    {
        string html = Shell();
        Assert.Contains("Focus must also place the container", html);
        Assert.Contains("if(inst&&typeof placeInstance==='function')placeInstance(inst);", html);
        // Tabs-mode activeId: most recently focused visible instance.
        Assert.Contains("inst.lastFocusedAt>best.lastFocusedAt", html);
    }

    [Fact]
    public void Interrupted_peek_cannot_hide_the_focused_app()
    {
        string html = Shell();
        Assert.Contains("function endAllPeeks()", html);
        Assert.Contains("endAllPeeks();close()", html);
        Assert.Contains("The most recently focused instance must stay visible in tabs mode.", html);
        // Chip DOM is recreated on render, which can swallow mouseleave and
        // strand a peek frame; focus changes must clean peeks up.
        Assert.Contains("document.addEventListener('asaAppInstanceFocus',()=>endAllPeeks());", html);
    }

    [Fact]
    public void Failed_mount_leaves_no_zombie_instance()
    {
        string html = Shell();
        Assert.Contains("[app] mount failed", html);
        Assert.Contains("container.remove();instanceMap.delete(id);", html);
    }

    [Fact]
    public void Stage_home_pill_is_wired_to_go_home_like_stage_back()
    {
        string html = Shell();
        Assert.Contains("id=\"stageHome\" title=\"Go to Hit List\"", html);
        Assert.Contains("$('stageHome').addEventListener('click',()=>leaveStageView(", html);
        // stageBack and stageHome share the exact go-home proceed step.
        Assert.Equal(2, CountOccurrences(html, "STAGE.classList.remove('open');restoreMount();setStatus('Ready when you are.','')"));
    }

    [Fact]
    public void Peek_defaults_to_chip_anchored_thumbnail_with_classic_overlay_option()
    {
        string html = Shell();
        // Default: ~260px thumbnail of the LIVE container (CSS transform
        // scale of the actual running view), anchored above the hovered chip.
        Assert.Contains("const TW=260,scale=0.3", html);
        Assert.Contains("transformOrigin='bottom left'", html);
        Assert.Contains("never a remount or a", html);
        Assert.Equal(2, CountOccurrences(html, "left:r.left,top:r.top,width:r.width,height:r.height"));
        // Settings option restores the classic large overlay; default thumbnail.
        Assert.Contains("id=\"phonePeekStyle\"", html);
        Assert.Contains("id=\"devPeekStyle\"", html);
        Assert.Contains("key:'peekStyle'", html);
        Assert.Contains("value=\"overlay\">Hover preview: large overlay", html);
        Assert.Contains("(state.settings&&state.settings.peekStyle==='overlay')?'overlay':'thumbnail'", html);
        // The frame is border-only: an opaque frame background (in a layer
        // above the peeked container) hid the preview content entirely.
        Assert.Contains("box-shadow:0 20px 60px rgba(0,0,0,.5);background:transparent}", html);
        // No reliable live-pixel capture exists in the current WebKit stack
        // (transformed peek containers never paint there), so peek is
        // disabled rather than shipping blank previews.
        Assert.Contains("const PEEK_AVAILABLE=false;", html);
        Assert.Contains("if(!PEEK_AVAILABLE)return;", html);
    }

    [Fact]
    public void Taskbar_home_minimizes_floating_windows()
    {
        string html = Shell();
        // tbHome handler + winbar minimize both use asa-min.
        Assert.Equal(2, CountOccurrences(html, "classList.add('asa-min')"));
        Assert.Contains("Floating windows overlay the Hit List", html);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0, at = 0;
        while ((at = haystack.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += needle.Length;
        }
        return count;
    }
}
