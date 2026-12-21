using AeroArena3D;
using Microsoft.Xna.Framework;
int port = int.Parse(args[0]);
int botsFirst = -1, botsSecond = -1;
bool firstSawSecond = false, secondSawFirst = false;
int botShotCount = 0, botDamageCount = 0;
using var first = new NetworkSession();
using var second = new NetworkSession();
first.OnRoomStateReceived += bots => botsFirst = bots.Length;
second.OnRoomStateReceived += bots => botsSecond = bots.Length;
first.OnPlayerStateReceived += state => firstSawSecond |= state.Slot == second.LocalSlot;
second.OnPlayerStateReceived += state => secondSawFirst |= state.Slot == first.LocalSlot;
first.OnShotReceived += shot => { if (shot.OwnerSlot >= NetworkSession.BotSlotBase) botShotCount++; };
first.OnDamageReceived += damage => { if (damage.AttackerSlot >= NetworkSession.BotSlotBase && damage.TargetSlot == first.LocalSlot) botDamageCount++; };
if (!first.StartClient("localhost", port, "First", 0)) return 1;
for (int i = 0; i < 150; i++)
{
    Tick(first);
    if (first.Connected && botsFirst == 5 && botShotCount > 0 && botDamageCount > 0) break;
    await Task.Delay(30);
}
Console.WriteLine($"First: connected={first.Connected} slot={first.LocalSlot} dedicated={first.IsDedicatedServer} bots={botsFirst} shots={botShotCount} damage={botDamageCount}");
if (!first.Connected || !first.IsDedicatedServer || botsFirst != 5 || botShotCount == 0 || botDamageCount == 0) return 2;
if (!second.StartClient("localhost", port, "Second", 1)) return 3;
for (int i = 0; i < 150; i++)
{
    Tick(first);
    Tick(second);
    if (second.Connected && botsFirst == 4 && botsSecond == 4 && firstSawSecond && secondSawFirst) break;
    await Task.Delay(30);
}
Console.WriteLine($"Second: connected={second.Connected} slot={second.LocalSlot} bots1={botsFirst} bots2={botsSecond} sees={firstSawSecond}/{secondSawFirst}");
if (!second.Connected || botsFirst != 4 || botsSecond != 4 || !firstSawSecond || !secondSawFirst || first.LocalSlot == second.LocalSlot) return 4;
second.Stop();
for (int i = 0; i < 150; i++)
{
    Tick(first);
    if (botsFirst == 5) break;
    await Task.Delay(30);
}
Console.WriteLine($"Second leaves: bots={botsFirst}");
return botsFirst == 5 ? 0 : 5;
static void Tick(NetworkSession node)
{
    node.Poll(0.03f);
    if (node.Connected)
        node.SendPlayerState(new RemotePlayerSnapshot { Slot=node.LocalSlot, Name="Probe", Position=new Vector3(0,150,0), Alive=true, Hull=100 });
}
