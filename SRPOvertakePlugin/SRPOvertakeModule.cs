using AssettoServer.Server.Plugin;
using Autofac;

namespace SRPOvertakePlugin;

public class SRPOvertakeModule : AssettoServerModule<SRPOvertakeConfiguration>
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<SRPOvertakePlugin>().AsSelf().As<IAssettoServerAutostart>().SingleInstance();
        builder.RegisterType<LeaderboardService>().AsSelf().SingleInstance();
    }
}
