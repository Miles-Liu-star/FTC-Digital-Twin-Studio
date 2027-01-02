using System.Numerics;

namespace PhysicsHost.Physics;

// Repeatable bench input schedule. No body writes after construction.
internal sealed class BioBench(int test,double power)
{
    public MecanumRig Prepare(MecanumRig rig)
    {
        if (rig.Mechanism==null || test is <1 or >6 || !(power>=0 && power<=1))
            throw new ArgumentException("BioBuzz test configuration");
        Piece Ball(string id,float x,float z,float velocity=0) =>
            new(id,new Vector3(x,0,z)-rig.Chassis.Position,new(velocity,0,0));
        Piece Ramp(string id,float s)=>Ball(id,.302f-.883f*s+.4695f*.035f,.003f+.4695f*s+.883f*.035f-.0028f);
        var first=Ball("piece-1",.35f,.0357f,-.2f);
        Piece[] pieces=test switch {
            2 or 5 => [first],
            3 => [Ramp("piece-1",.22f),Ramp("piece-2",.12f)],
            6 => [first,Ball("piece-2",.51f,.0357f,-.32f)],
            _=>[]
        };
        return rig with { Mechanism=rig.Mechanism with { Pieces=pieces } };
    }

    private Input[]? commands;
    private (double,double,double)? previous;
    public void Update(RigidWorld world)
    {
        if (test==1) return;
        double t=world.Steps*PhysicsSettings.StepMs;
        bool fire=test>=5 && t>=1600;
        double fly=test==4 && t<4000 || test>=5 ? power : 0;
        double feed=test switch { 2=>t<280 ? 1 : t<680 ? -1 : 0, 3=>t<800 ? .8 : t<1600 ? -.8 : 0,
            5 or 6=>1, _=>0 };
        commands??=world.Axes.Where(a=>a.Role is "Intake" or "Flywheel" or "Gate")
            .Select(a=>new Input(a.Id,0)).ToArray();
        var axes=commands;
        // Id order is established by the snapshot, independent of display names.
        if (world.Steps==0 || previous!=(feed,fly,fire ? 1d : 0d)) {
            previous=(feed,fly,fire ? 1d : 0d);
            var roles=world.Axes.ToDictionary(a=>a.Id,a=>a.Role);
            for (int i=0;i<axes.Length;i++) axes[i]=axes[i] with {
                Power=roles[axes[i].Id] switch { "Gate"=>fire ? 1 : 0, "Flywheel"=>fly, _=>feed }
            };
            world.SetMechanisms(axes);
        }
    }
}
