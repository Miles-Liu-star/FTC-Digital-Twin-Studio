using System.Threading;

namespace Studio
{
    // One definition for the pristine viewport and a fresh editor draft.
    // Upgrade the same four mounting nodes as existing editable defaults.
    internal static class DefaultRobotTemplate
    {
        static void Box(RobotModel model,string name,string color,double x,double y,double z,double w,double depth,double height)
        {
            var node=RobotNode.Create("Box",name,model.Root.Id);
            node.Position=new[]{x,y,z};
            node.Size=new[]{w,depth,height};
            node.Color=color;
            model.Nodes.Add(node);
        }

        internal static RobotModel Geometry()
        {
            var model=RobotModel.New();
            model.ModelId=ModelEntry.DefaultId;
            model.DisplayName=Ui.Pick("默认机器人","Default Robot");
            Box(model,Ui.Pick("车身","Body"),"#00C9D6",0,0,96,370,310,120);
            foreach (int x in new[]{-1,1}) foreach (int y in new[]{-1,1}) {
                string name=x<0 ? (y<0 ? Ui.Pick("右后轮块","Rear right block") : Ui.Pick("左后轮块","Rear left block")) :
                    (y<0 ? Ui.Pick("右前轮块","Front right block") : Ui.Pick("左前轮块","Front left block"));
                Box(model,name,"#1B2738",120*x,180*y,72,134,66,144);
            }
            Box(model,Ui.Pick("前向标记","Front marker"),"#FFFFFF",146,0,166,50,260,20);
            Box(model,Ui.Pick("中心标记","Center marker"),"#FFFFFF",0,0,166,210,45,20);
            MecanumInstall.Upgrade(model);
            return model;
        }

        internal static RobotModel Create(CancellationToken token)
        {
            return CollisionModel.Generate(Geometry(),"All","Balanced",true,token);
        }
    }
}
