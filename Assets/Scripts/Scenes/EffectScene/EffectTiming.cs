using System;using System.Linq;

internal static class EffectTiming {
 internal static EffectLayer[] Family(MotionMakerDocument doc,EffectLayer layer)=>layer.assembly?new[]{layer}.Concat(EffectAssemblies.Members(doc,layer.id)).Distinct().ToArray():string.IsNullOrEmpty(layer.part)?doc.effects.Where(e=>e.id==layer.id||e.parentId==layer.id).ToArray():new[]{layer};
 internal static void Start(MotionMakerDocument doc,EffectLayer layer,int value){
  var family=Family(doc,layer);int delta=checked(value-layer.startFrame);if(delta==0)return;
  // Split only resource bundles also used outside the shifted family.
  var bundles=family.Where(e=>!e.assembly&&!string.IsNullOrEmpty(e.group)).GroupBy(e=>e.group).ToDictionary(g=>g.Key,g=>doc.effects.Any(e=>!family.Contains(e)&&e.group==g.Key)?Guid.NewGuid().ToString("N"):g.Key);
  foreach(var member in family){int target=member==layer?value:Math.Max(0,checked(member.startFrame+delta));member.MoveStart(target,doc.objects.First(o=>o.id==member.id));if(!member.assembly&&!string.IsNullOrEmpty(member.group))member.group=bundles[member.group];}
 }
}
