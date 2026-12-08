using System;
using System.Collections.Generic;
using System.Linq;
using InventarioCompras;
using Mirror;

static class SmokeBreakTests
{
    public static void Run(Action<bool,string> check)
    {
        check(SmokeBreakRules.Check(true,false,true,true,false,0,0)==SmokeBreakReason.Ready,"door pause starts with free hands and no pending work");
        check(SmokeBreakRules.Check(false,false,true,true,false,0,0)==SmokeBreakReason.Disabled,"disabled pause cannot start");
        check(SmokeBreakRules.Check(true,true,true,true,false,0,0)==SmokeBreakReason.Busy,"save and inventory operations prevent a new pause");
        check(SmokeBreakRules.Check(true,false,false,true,false,0,0)==SmokeBreakReason.Hands,"held boxes and tools prevent starting without replacing equipment");
        check(SmokeBreakRules.Check(true,false,true,false,false,0,0)==SmokeBreakReason.Outside,"pause cannot be requested inside the store");
        check(SmokeBreakRules.Check(true,false,true,true,true,0,0)==SmokeBreakReason.Vehicle,"pause cannot begin while driving");
        check(SmokeBreakRules.Check(true,false,true,true,false,15,16)==SmokeBreakReason.Cooldown && SmokeBreakRules.Check(true,false,true,true,false,16,16)==SmokeBreakReason.Ready,"cooldown has an exact retry boundary");
        check(SmokeBreakRules.IsExterior(false,false),"open sky is exterior without any front door distance restriction");
        check(SmokeBreakRules.IsExterior(true,true),"awning with reachable open sky remains exterior");
        check(!SmokeBreakRules.IsExterior(true,false),"roofed interior without a clear path to open sky is not exterior");
        check(SmokeBreakRules.HintVisible(true,10,0),"entrance hint is visible without relying on the game's roof-based indoor classification");
        check(SmokeBreakRules.HintVisible(false,10,14),"a denied key press explains itself even away from the door");
        check(!SmokeBreakRules.HintVisible(false,14,14),"temporary denial hint expires at its exact boundary");
        int inhales=0,exhales=0; bool wasInhale=false,wasExhale=false;
        for(int frame=0;frame<=1400;frame++)
        {
            double elapsed=frame/100.0; var pose=SmokeBreakRules.Pose(elapsed);
            check(pose.Mouth>=0 && pose.Mouth<=1 && pose.Exhale>=0 && pose.Exhale<=1,"animation interpolation stays within bounds");
            check(!pose.Flame || (elapsed>=.7 && elapsed<2.4),"lighter flame appears only during ignition");
            check(pose.Exhale==0 || pose.Lit,"no exhaled smoke before the joint is lit");
            check(pose.Complete==(elapsed>=SmokeBreakRules.Duration),"animation always finishes after twelve seconds");
            bool inhale=pose.Mouth>0,exhale=pose.Exhale>0;
            if(inhale && !wasInhale) inhales++; if(exhale && !wasExhale) exhales++;
            wasInhale=inhale; wasExhale=exhale;
        }
        check(inhales==3 && exhales==3,"timeline contains three separated puffs and exhalations");
        check(!SmokeBreakRules.Pose(-3).Lit && SmokeBreakRules.Pose(double.NaN).Complete && SmokeBreakRules.Pose(double.PositiveInfinity).Complete,"invalid clock offsets cannot leave a permanent effect");
        var candidates=new[] { 10,20,30 };
        check(SmokeBreakRules.SelectKey(0,candidates,new HashSet<int>{10})==20,"automatic key skips the cargo selector or native mapping");
        check(SmokeBreakRules.SelectKey(30,candidates,new HashSet<int>{10})==30,"a free requested key is respected");
        check(SmokeBreakRules.SelectKey(10,candidates,new HashSet<int>{10})==20,"a newly conflicting requested key falls back safely");
        check(SmokeBreakRules.SelectKey(99,candidates,new HashSet<int>())==10,"unsupported key cannot bypass the allowed key list");
        check(SmokeBreakRules.SelectKey(0,candidates,new HashSet<int>(candidates))==0,"fully assigned keyboard disables the action rather than stealing a binding");
        var gate=new SmokeBreakSequence("store-a");
        check(gate.Accept("store-a",1)==SmokeSequenceResult.New && gate.Accept("store-a",1)==SmokeSequenceResult.Replay,"repeated start message never triggers a second animation");
        check(gate.Accept("store-b",2)==SmokeSequenceResult.Reject && gate.Last==1,"another store session cannot change sequence state");
        check(gate.Accept("store-a",2)==SmokeSequenceResult.New && gate.Accept("store-a",1)==SmokeSequenceResult.Replay,"late start replays cannot override a newer stop");
        check(gate.Accept("store-a",0)==SmokeSequenceResult.Reject && new SmokeBreakSequence("store-b").Accept("store-b",1)==SmokeSequenceResult.New,"new world gets a fresh sequence without accepting an uninitialized request");
        var random=new Random(908121);
        for(int i=0;i<1000;i++)
        {
            double upper=.15+random.NextDouble()*.3,lower=.15+random.NextDouble()*.3;
            check(SmokeBreakPoseMath.Elbow(upper,lower,random.NextDouble()*2,out double distance,out double along,out double height),"valid arm lengths can solve a reachable pose");
            check(distance<=upper+lower && distance>=Math.Abs(upper-lower) && height>=0,"arm pose never stretches or inverts bone lengths");
            check(Math.Abs(along*along+height*height-upper*upper)<1e-8 && Math.Abs((distance-along)*(distance-along)+height*height-lower*lower)<1e-8,"solved elbow preserves both native bone lengths");
        }
        check(!SmokeBreakPoseMath.Elbow(0,.3,.2,out _,out _,out _) && !SmokeBreakPoseMath.Elbow(double.NaN,.3,.2,out _,out _,out _),"invalid arm rig falls back without applying a pose");
        SmokeBreakMessages.Register();
        var channels = new[] { NetworkMessages.GetId<SmokeBreakRequest>(),NetworkMessages.GetId<SmokeBreakReply>(),
            NetworkMessages.GetId<CargoRequest>(),NetworkMessages.GetId<CargoReply>(),NetworkMessages.GetId<BoardRequestFrame>(),NetworkMessages.GetId<BoardReplyFrame>(),
            NetworkMessages.GetId<CommandMessage>(),NetworkMessages.GetId<RpcMessage>(),NetworkMessages.GetId<SpawnMessage>(),NetworkMessages.GetId<ObjectDestroyMessage>() };
        check(channels.Distinct().Count()==channels.Length,"cosmetic messages have distinct channels from cargo, board and core native spawn/RPC messages");
        var writer=new NetworkWriter();
        var request=new SmokeBreakRequest { Action=1,Sequence=81,Session="store-a" };
        NetworkMessages.Pack(request,writer);
        var requestReader=new NetworkReader(writer.ToArraySegment());
        check(requestReader.ReadUShort()==NetworkMessages.GetId<SmokeBreakRequest>(),"start request uses the expected actual Mirror message identifier");
        var decoded=Reader<SmokeBreakRequest>.read(requestReader);
        check(decoded.Action==1 && decoded.Sequence==81 && decoded.Session=="store-a","actual Mirror request encoding retains action, sequence and world session");
        foreach(byte kind in new byte[]{0,1,2,3})
        {
            writer.Reset();
            var message=new SmokeBreakReply { Kind=kind,Sequence=81,Player=234,StartedAt=1234.125,Reason=SmokeBreakReason.Hands,Session="store-a" };
            NetworkMessages.Pack(message,writer);
            var replyReader=new NetworkReader(writer.ToArraySegment());
            check(replyReader.ReadUShort()==NetworkMessages.GetId<SmokeBreakReply>(),"cosmetic reply uses its own actual Mirror message identifier");
            var reply=Reader<SmokeBreakReply>.read(replyReader);
            check(reply.Kind==kind && reply.Sequence==81 && reply.Player==234 && reply.StartedAt==1234.125 && reply.Session=="store-a" && reply.Reason==SmokeBreakReason.Hands,"start, stop, hello and denial messages preserve actor and synchronized animation clock");
        }
    }
}
