using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

internal static class HissatsuShopUnlocks
{
    internal static void Write(string root, IEnumerable<string> techniques)
    {
        var keys = techniques.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        if (keys.Length == 0) return;
        string directory = Path.Combine(root, "scripts");Directory.CreateDirectory(directory);
        string script = "local techniques={" + string.Join(",", keys.Select(k => JsonConvert.ToString(k))) + "}\n" + Runtime;
        File.WriteAllText(Path.Combine(directory, "hissatsumaker_free_unlocks.lua"), script, new UTF8Encoding(false));
        string manifest = Path.Combine(directory, "scripts.toml");
        if (!File.Exists(manifest)) File.WriteAllText(manifest, "type = \"VRFW.Script\"\nschema = 1\n", new UTF8Encoding(false));
        File.AppendAllText(manifest, "\n[[script]]\nfile = \"hissatsumaker_free_unlocks.lua\"\nbudget = 100000\n", new UTF8Encoding(false));
    }

    // VRFW's earned records accept move ids as well as item ids (the native
    // shop_row_locks.mark_owned uses saved players' card_moves in the same way).
    // This opens eligibility only; it never adds a book to the inventory.
    internal const string Runtime = @"
local info,warn=VRFW.logger('hissatsumaker_free_unlocks')
local missing={}
local failed=false
local function unlock()
  if VRFW.online_play() then return end
  local moves={}
  for _,key in ipairs(techniques) do
    local id=VRFW.ids.technique(key)
    if id and id~=0 then
      if not VRFW.earned.has(id) then moves[#moves+1]=id end
    elseif not missing[key] then
      missing[key]=true
      warn('Free technique is not available: '..key)
    end
  end
  if #moves>0 then
    local count=VRFW.earned.mark(moves)
    info('Unlocked free technique(s): '..tostring(count))
  end
end
local function apply()
  local ok,why=pcall(unlock)
  if not ok and not failed then warn('Free technique unlock is pending: '..tostring(why)) end
  failed=not ok
end
VRFW.on('save:loaded:post',apply)
VRFW.on('save:slot_load',apply)
VRFW.on('menu:open',apply)
";
}
