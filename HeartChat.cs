<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net8.0-android;net8.0-windows10.0.19041.0</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <RootNamespace>QuestHeartChat</RootNamespace>
    <UseMaui>true</UseMaui>
    <SingleProject>true</SingleProject>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <ApplicationTitle>QuestHeartChat</ApplicationTitle>
    <ApplicationId>com.custom.questheartchat</ApplicationId>
    <ApplicationDisplayVersion>1.0</ApplicationDisplayVersion>
    <ApplicationVersion>1</ApplicationVersion>
    <SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'">29.0</SupportedOSPlatformVersion>
    <SupportedOSPlatformVersion Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'windows'">10.0.19041.0</SupportedOSPlatformVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Maui.Controls" Version="8.0.91" />
    <PackageReference Include="Plugin.BLE" Version="3.1.0" />
    <PackageReference Include="Zeroconf" Version="3.7.16" />
  </ItemGroup>
</Project>
<?xml version="1.0" encoding="utf-8"?>
<manifest xmlns:android="http://android.com">
  <uses-permission android:name="android.permission.INTERNET" />
  <uses-permission android:name="android.permission.ACCESS_NETWORK_STATE" />
  <uses-permission android:name="android.permission.CHANGE_WIFI_MULTICAST_STATE" />
  <uses-permission android:name="android.permission.BLUETOOTH" android:maxSdkVersion="30" />
  <uses-permission android:name="android.permission.BLUETOOTH_ADMIN" android:maxSdkVersion="30" />
  <uses-permission android:name="android.permission.BLUETOOTH_SCAN" android:usesPermissionFlags="neverForLocation" />
  <uses-permission android:name="android.permission.BLUETOOTH_CONNECT" />
  <uses-permission android:name="android.permission.ACCESS_FINE_LOCATION" android:maxSdkVersion="30" />
  <application android:allowBackup="true" android:label="QuestHeartChat" android:supportsRtl="true" />
</manifest>
namespace QuestHeartChat;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        return builder.Build();
    }
}
<?xml version="1.0" encoding="UTF-8" ?>
<Application xmlns="http://microsoft.com"
             xmlns:x="http://microsoft.com"
             x:Class="QuestHeartChat.App">
    <Application.MainPage>
        <ContentPage BackgroundColor="#121212">
            <ScrollView Padding="20">
                <VerticalStackLayout Spacing="12">
                    <Label x:Name="LblBpm" Text="♥ -- BPM (0 →)" FontSize="28" FontAttributes="Bold" TextColor="White" />
                    <Label x:Name="LblMinMax" Text="Session Min: -- | Peak: --" FontSize="14" TextColor="#BBBBBB" />
                    <Label x:Name="LblStatus" Text="Status: Ready (Zero-IP Auto-Discovery)" FontSize="14" TextColor="#4ADE80" />

                    <Label Text="High Heart Rate Threshold (BPM):" TextColor="White" FontAttributes="Bold" />
                    <Entry x:Name="EntryThreshold" Text="120" Keyboard="Numeric" TextColor="White" BackgroundColor="#222222" />

                    <Label Text="Rotating Statuses (separate with | ):" TextColor="White" FontAttributes="Bold" />
                    <Entry x:Name="EntryStatuses" Text="Chilling in VRC | Vibe Check | Dancing" TextColor="White" BackgroundColor="#222222" />

                    <HorizontalStackLayout Spacing="8">
                        <CheckBox x:Name="CbHr" IsChecked="True" />
                        <Label Text="Show Heart Rate, Change (↑/↓) &amp; Zone" TextColor="White" VerticalOptions="Center" />
                    </HorizontalStackLayout>

                    <HorizontalStackLayout Spacing="8">
                        <CheckBox x:Name="CbStatus" IsChecked="True" />
                        <Label Text="Show Rotating Status Text" TextColor="White" VerticalOptions="Center" />
                    </HorizontalStackLayout>

                    <HorizontalStackLayout Spacing="8">
                        <CheckBox x:Name="CbBatteryTime" IsChecked="True" />
                        <Label Text="Show Battery &amp; Local Time" TextColor="White" VerticalOptions="Center" />
                    </HorizontalStackLayout>

                    <Button x:Name="BtnStart" Text="Scan HR Strap &amp; Start Zero-IP OSC" BackgroundColor="#2563EB" TextColor="White" Clicked="OnStartClicked" />
                    <Button x:Name="BtnStop" Text="Stop" BackgroundColor="#DC2626" TextColor="White" Clicked="OnStopClicked" />

                    <Label Text="Saved High Heart Rate Log:" FontSize="16" FontAttributes="Bold" TextColor="White" Margin="0,12,0,0" />
                    <Button Text="Clear Log" BackgroundColor="#374151" TextColor="White" Clicked="OnClearLogClicked" />
                    <Label x:Name="LblLog" Text="No high heart rate events recorded yet." TextColor="#E5E7EB" BackgroundColor="#1F2937" Padding="12" FontSize="13" />
                </VerticalStackLayout>
            </ScrollView>
        </ContentPage>
    </Application.MainPage>
</Application>
using System.Net;
using System.Net.Sockets;
using System.Text;
using Plugin.BLE;
using Plugin.BLE.Abstractions.Contracts;
using Zeroconf;

namespace QuestHeartChat;

public partial class App : Application
{
    private static readonly Guid HrServiceUuid = Guid.Parse("0000180d-0000-1000-8000-00805f9b34fb");
    private static readonly Guid HrCharUuid = Guid.Parse("00002a37-0000-1000-8000-00805f9b34fb");

    private readonly UdpClient _udp = new();
    private readonly HashSet<IPEndPoint> _targets = new() { new IPEndPoint(IPAddress.Loopback, 9000) };
    private IDevice? _connectedDevice;
    private CancellationTokenSource? _cts;

    private int _currentBpm;
    private int _previousBpm;
    private int _lastDelta;
    private int _minBpm;
    private int _maxBpm;
    private int _statusIdx;
    private int _tick;
    private long _lastLoggedSec;

    public App()
    {
        InitializeComponent();
        LblLog.Text = Preferences.Get("high_hr_log", "No high heart rate events recorded yet.");
    }

    private async void OnStartClicked(object? sender, EventArgs e)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

#if ANDROID
        await Permissions.RequestAsync<Permissions.Bluetooth>();
        await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
#endif

        LblStatus.Text = "Status: Auto-discovering VRChat & scanning HR strap...";
        _ = DiscoverVrChatOnWifiAsync(token);
        _ = ScanAndConnectHrAsync(token);
        _ = RunMagicChatboxLoopAsync(token);
    }

    private void OnStopClicked(object? sender, EventArgs e)
    {
        _cts?.Cancel();
        LblStatus.Text = "Status: Stopped";
    }

    private void OnClearLogClicked(object? sender, EventArgs e)
    {
        Preferences.Remove("high_hr_log");
        LblLog.Text = "No high heart rate events recorded yet.";
    }

    private async Task DiscoverVrChatOnWifiAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var hosts = await ZeroconfResolver.ResolveAsync("_osc._udp.local.", scanTime: TimeSpan.FromSeconds(3));
                foreach (var host in hosts)
                {
                    if (host.DisplayName.Contains("VRChat", StringComparison.OrdinalIgnoreCase) &&
                        IPAddress.TryParse(host.IPAddress, out var ip))
                    {
                        var port = host.Services.Values.FirstOrDefault()?.Port ?? 9000;
                        lock (_targets) { _targets.Add(new IPEndPoint(ip, port)); }
                        MainThread.BeginInvokeOnMainThread(() =>
                            LblStatus.Text = $"Status: Found VRChat on Wi-Fi ({ip}) + Localhost");
                    }
                }
            }
            catch { }
            await Task.Delay(10000, token);
        }
    }

    private async Task ScanAndConnectHrAsync(CancellationToken token)
    {
        var adapter = CrossBluetoothLE.Current.Adapter;
        adapter.DeviceDiscovered += async (_, a) =>
        {
            if (_connectedDevice != null) return;
            try
            {
                await adapter.StopScanningForDevicesAsync();
                await adapter.ConnectToDeviceAsync(a.Device);
                _connectedDevice = a.Device;
                MainThread.BeginInvokeOnMainThread(() => LblStatus.Text = $"Status: Connected to {a.Device.Name}");

                var service = await a.Device.GetServiceAsync(HrServiceUuid);
                var characteristic = await service.GetCharacteristicAsync(HrCharUuid);
                characteristic.ValueUpdated += (_, args) => OnHeartRateBytes(args.Characteristic.Value);
                await characteristic.StartUpdatesAsync();
            }
            catch { _connectedDevice = null; }
        };

        while (!token.IsCancellationRequested)
        {
            if (_connectedDevice == null)
            {
                try { await adapter.StartScanningForDevicesAsync(new[] { HrServiceUuid }, cancellationToken: token); }
                catch { }
            }
            await Task.Delay(5000, token);
        }
    }

    private void OnHeartRateBytes(byte[] data)
    {
        if (data == null || data.Length < 2) return;
        bool is16Bit = (data[0] & 0x01) != 0;
        int bpm = is16Bit && data.Length >= 3 ? (data[2] << 8) | data[1] : data[1];
        if (bpm <= 0) return;

        _lastDelta = _previousBpm > 0 ? bpm - _previousBpm : 0;
        _previousBpm = bpm;
        _currentBpm = bpm;

        if (_minBpm == 0 || bpm < _minBpm) _minBpm = bpm;
        if (bpm > _maxBpm) _maxBpm = bpm;

        int threshold = int.TryParse(EntryThreshold.Text, out var t) ? t : 120;
        if (bpm >= threshold)
        {
            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (nowSec != _lastLoggedSec)
            {
                _lastLoggedSec = nowSec;
                SaveHighHr(bpm, _lastDelta);
            }
        }

        SendOscInt("/avatar/parameters/Heartrate", bpm);
        SendOscInt("/avatar/parameters/HeartrateDelta", _lastDelta);
        SendOscFloat("/avatar/parameters/HeartratePercent", Math.Clamp(bpm / 200f, 0f, 1f));

        MainThread.BeginInvokeOnMainThread(() =>
        {
            string dStr = _lastDelta > 0 ? $"+{_lastDelta} ↑" : _lastDelta < 0 ? $"{_lastDelta} ↓" : "0 →";
            LblBpm.Text = $"♥ {bpm} BPM ({dStr})";
            LblMinMax.Text = $"Session Min: {_minBpm} | Peak: {_maxBpm}";
        });
    }

    private void SaveHighHr(int bpm, int delta)
    {
        string existing = Preferences.Get("high_hr_log", "");
        string dStr = delta > 0 ? $"+{delta}" : $"{delta}";
        string entry = $"[{DateTime.Now:MMM d, h:mm:ss tt}] {bpm} BPM ({dStr}) — {GetZone(bpm)}";
        string combined = string.IsNullOrWhiteSpace(existing) ? entry : $"{entry}\n{existing}";
        string trimmed = string.Join("\n", combined.Split('\n').Take(200));
        Preferences.Set("high_hr_log", trimmed);
        MainThread.BeginInvokeOnMainThread(() => LblLog.Text = trimmed);
    }

    private async Task RunMagicChatboxLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var lines = new List<string>();
            int threshold = int.TryParse(EntryThreshold.Text, out var t) ? t : 120;

            if (CbHr.IsChecked && _currentBpm > 0)
            {
                string icon = _currentBpm >= threshold ? "⚠️" : "♥";
                string dStr = _lastDelta > 0 ? $"(+{_lastDelta} ↑)" : _lastDelta < 0 ? $"({_lastDelta} ↓)" : "(0 →)";
                lines.Add($"{icon} {_currentBpm} bpm {dStr} [{GetZone(_currentBpm)}]");
            }

            if (CbStatus.IsChecked && !string.IsNullOrWhiteSpace(EntryStatuses.Text))
            {
                var statuses = EntryStatuses.Text.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                if (statuses.Length > 0)
                {
                    lines.Add(statuses[_statusIdx % statuses.Length]);
                    if (++_tick % 5 == 0) _statusIdx++;
                }
            }

            if (CbBatteryTime.IsChecked)
            {
                int bat = (int)(Battery.Default.ChargeLevel * 100);
                string batStr = bat >= 0 ? $"🔋 {bat}% | " : "";
                lines.Add($"{batStr}🕒 {DateTime.Now:h:mm tt}");
            }

            if (lines.Count > 0)
                SendOscChatbox(string.Join("\n", lines));

            await Task.Delay(2000, token);
        }
    }

    private static string GetZone(int bpm) => bpm switch
    {
        <= 0 => "Idle",
        < 85 => "Chill",
        < 115 => "Active",
        < 145 => "Cardio",
        _ => "Peak"
    };

    private void SendOscChatbox(string text)
    {
        if (text.Length > 144) text = text[..144];
        using var ms = new MemoryStream();
        WriteOscStr(ms, "/chatbox/input");
        WriteOscStr(ms, ",sTF");
        WriteOscStr(ms, text);
        BroadcastUdp(ms.ToArray());
    }

    private void SendOscInt(string addr, int val)
    {
        using var ms = new MemoryStream();
        WriteOscStr(ms, addr);
        WriteOscStr(ms, ",i");
        var bytes = BitConverter.GetBytes(val);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        ms.Write(bytes);
        BroadcastUdp(ms.ToArray());
    }

    private void SendOscFloat(string addr, float val)
    {
        using var ms = new MemoryStream();
        WriteOscStr(ms, addr);
        WriteOscStr(ms, ",f");
        var bytes = BitConverter.GetBytes(val);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        ms.Write(bytes);
        BroadcastUdp(ms.ToArray());
    }

    private static void WriteOscStr(MemoryStream ms, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        ms.Write(b);
        ms.WriteByte(0);
        int pad = (4 - ((b.Length + 1) % 4)) % 4;
        for (int i = 0; i < pad; i++) ms.WriteByte(0);
    }

    private void BroadcastUdp(byte[] packet)
    {
        IPEndPoint[] snapshot;
        lock (_targets) { snapshot = _targets.ToArray(); }
        foreach (var ep in snapshot)
        {
            try { _udp.Send(packet, packet.Length, ep); } catch { }
        }
    }
}
name: Build Phone, Quest 3 & Windows PC
on: [push, workflow_dispatch]
jobs:
  build-android-quest:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'
      - run: dotnet workload install maui-android
      - run: dotnet publish -f net8.0-android -c Release -p:AndroidPackageFormat=apk
      - uses: actions/upload-artifact@v4
        with:
          name: QuestHeartChat-Android-Quest-APK
          path: bin/Release/net8.0-android/publish/*-Signed.apk

  build-windows-pc:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'
      - run: dotnet workload install maui-windows
      - run: dotnet publish -f net8.0-windows10.0.19041.0 -c Release -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true
      - uses: actions/upload-artifact@v4
        with:
          name: QuestHeartChat-Windows-PC
          path: bin/Release/net8.0-windows10.0.19041.0/win10-x64/publish/
