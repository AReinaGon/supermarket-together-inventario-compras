using System;
using System.Collections.Generic;
using System.Linq;
using InventarioCompras;
using Mirror;

static class CargoSlotsTests
{
    static string Layout(PlayerCargoInventory inv,CargoBox hand) => string.Join(";",inv.Boxes.Zip(inv.BoxSlots,(b,s)=>s+":"+b.Source+":"+b.Units)
        .Concat(hand==null?Array.Empty<string>():new[]{inv.ActiveSlot+":"+hand.Source+":"+hand.Units}).OrderBy(s=>s));
    static void SaveCycle(PlayerCargoInventory inv)
    {
        var physical=new List<(CargoBox Box,int Slot)>();
        while(inv.Count>0) inv.TransferFirst(box=>physical.Add((box,inv.FirstSlot)));
        foreach(var item in physical) if(!inv.RestoreStored(item.Box,item.Slot,inv.Revision,()=>{})) throw new Exception("restore failed");
    }
    public static void Run(Action<bool,string> check)
    {
        var inv=new PlayerCargoInventory(); CargoBox hand=null;
        for(int i=0;i<6;i++)
        {
            var incoming=new CargoBox(i%2,i+1,i+1);
            check(inv.Collect(hand,incoming,inv.Revision,()=>{}),"six box pickups fit fixed slots"); hand=incoming;
        }
        string full=Layout(inv,hand); int removes=0;
        check(!inv.Collect(hand,new CargoBox(0,1,7),inv.Revision,()=>removes++) && removes==0,"seventh box stays physical without changing a full belt");
        for(int i=0;i<6;i++) { int target=CargoSelection.WheelSlot(inv.ActiveSlot,1); inv.SelectSlot(target,hand,inv.Revision,out var next); hand=next; check(Layout(inv,hand)==full,"wheel forward preserves the physical location of every full slot"); }
        for(int i=0;i<6;i++) { int target=CargoSelection.WheelSlot(inv.ActiveSlot,-1); inv.SelectSlot(target,hand,inv.Revision,out var next); hand=next; check(Layout(inv,hand)==full,"wheel backward is the inverse without reordering or losing boxes"); }
        int selected=inv.ActiveSlot; SaveCycle(inv);
        check(inv.ActiveSlot==selected && Layout(inv,hand)==full,"live autosave preserves selected slot and every stored box position");
        var restoring=new PlayerCargoInventory();
        try { restoring.RestoreStored(new CargoBox(0,8,90),3,restoring.Revision,()=>throw new InvalidOperationException("source unavailable")); } catch(InvalidOperationException) { }
        check(restoring.Count==0 && restoring.Revision==0 && restoring.ActiveSlot==0,"failed restoration leaves the slot map unchanged");
        check(restoring.RestoreStored(new CargoBox(0,8,90),3,restoring.Revision,()=>{}) && restoring.BoxSlots.Single()==3 && !restoring.RestoreStored(new CargoBox(0,8,91),3,restoring.Revision,()=>{}),"restoration retries into its original slot without duplicating an occupied location");
        inv=new PlayerCargoInventory(); hand=null;
        for(int i=0;i<3;i++) { var incoming=new CargoBox(0,10,i+1); inv.Collect(hand,incoming,inv.Revision,()=>{}); hand=incoming; }
        check(inv.SelectSlot(3,hand,inv.Revision,out var empty) && empty==null && inv.Count==3,"wheel selects a free slot and stores the hand atomically"); hand=null;
        string stored=Layout(inv,hand);
        check(inv.SelectSlot(4,null,inv.Revision,out empty) && empty==null && Layout(inv,null)==stored,"selecting another free slot does not move stored boxes");
        var extra=new CargoBox(1,8,20); inv.Collect(null,extra,inv.Revision,()=>{}); hand=extra;
        check(inv.ActiveSlot==4 && inv.Count==3,"new pickup enters the selected empty slot");
        var fifo=new List<long>();
        for(int i=0;i<4;i++) { inv.Swap(hand,inv.Revision,out var next); hand=next; fifo.Add(hand.Source); }
        check(fifo.SequenceEqual(new long[]{1,2,3,20}),"Q traverses only actual objects in circular FIFO order");
        var before=Layout(inv,hand); int revision=inv.Revision;
        check(!inv.SelectSlot(6,hand,revision,out _) && !inv.SelectSlot(-1,hand,revision,out _) && !inv.SelectSlot(0,hand,revision-1,out _) && inv.Revision==revision && Layout(inv,hand)==before,"invalid or stale slot selection preserves exact state");
        foreach(int steps in new[]{-101,-7,-6,-1,0,1,6,7,101}) check(CargoSelection.WheelSlot(CargoSelection.WheelSlot(2,steps),-steps)==2,"wheel supports circular movement in both directions");
        PlayerCargoMessages.Register(); var writer=new NetworkWriter();
        var valid=new CargoReply { ActiveSlot=4,Products=new[]{0,0},Quantities=new[]{3,0},Slots=new[]{0,5} };
        Writer<CargoReply>.write(writer,valid);
        var restored=Reader<CargoReply>.read(new NetworkReader(writer.ToArraySegment()));
        check(restored.ActiveSlot==4 && restored.Slots.SequenceEqual(new[]{0,5}),"wire snapshot preserves selected free slot and fixed stored locations");
        var corrupt=writer.ToArray(); corrupt[26]=8;
        try { Reader<CargoReply>.read(new NetworkReader(new ArraySegment<byte>(corrupt))); check(false,"bad active slot rejected"); } catch(InvalidOperationException) { check(true,"bad active slot rejected"); }
        valid.Slots=new[]{0,0};
        try { Writer<CargoReply>.write(writer,valid); check(false,"duplicate slot rejected"); } catch(InvalidOperationException) { check(true,"duplicate slot rejected"); }
        var random=new Random(908122);
        for(int scenario=0;scenario<150;scenario++)
        {
            var world=Enumerable.Range(1,20).Select(i=>new CargoBox(i%3,random.Next(0,20),i)).ToList();
            var totals=Enumerable.Range(0,3).Select(id=>world.Where(b=>b.Product==id).Sum(b=>(long)b.Units)).ToArray();
            var placed=new long[3]; var players=new[]{new PlayerCargoInventory(),new PlayerCargoInventory()}; var hands=new CargoBox[2];
            for(int step=0;step<150;step++)
            {
                int who=random.Next(2); inv=players[who];
                switch(random.Next(6))
                {
                    case 0:
                        if(world.Count>0) { var box=world[0]; if(inv.Collect(hands[who],box,inv.Revision,()=>world.RemoveAt(0))) hands[who]=box; }
                        break;
                    case 1:
                        if(inv.SelectSlot(CargoSelection.WheelSlot(inv.ActiveSlot,random.Next(2)==0?1:-1),hands[who],inv.Revision,out var chosen)) hands[who]=chosen;
                        break;
                    case 2: if(inv.Swap(hands[who],inv.Revision,out var next)) hands[who]=next; break;
                    case 3: SaveCycle(inv); break;
                    case 4:
                        if(hands[who]!=null && hands[who].Units>0) { hands[who].Units--; placed[hands[who].Product]++; }
                        break;
                    case 5: if(inv.Store(hands[who],inv.Revision)) hands[who]=null; break;
                }
                var all=world.Concat(players.SelectMany(p=>p.Boxes)).Concat(hands.Where(h=>h!=null)).ToArray();
                check(all.Length==20 && all.Select(b=>b.Source).Distinct().Count()==20,"mixed two player wheel, Q, pickup, save and free-hand actions preserve unique ownership including empty boxes");
                check(Enumerable.Range(0,3).All(id=>totals[id]==placed[id]+all.Where(b=>b.Product==id).Sum(b=>(long)b.Units)),"fixed slot operations conserve every unit of each product");
                check(players.All(p=>p.Count<=5 && p.BoxSlots.Distinct().Count()==p.Count && p.BoxSlots.All(slot=>slot>=0 && slot<6 && slot!=p.ActiveSlot)),"every stored box has a distinct valid location outside the active hand slot");
            }
        }
    }
}
