using Com0com.Core;

namespace Com0com.Cli;

internal static class Help
{
    public const string Main = """
        setupcn - NewVirtualSerial command line (virtual serial port pairs, com0com driver)

        Usage:
          setupcn [options] <command> [arguments]
          setupcn                      start an interactive shell

        Port pairs:
          list                                  list installed pairs and their parameters
          pair add [<n>] [-a <prms>] [-b <prms>] [--both <prms>]
                                                install a pair CNCA<n>/CNCB<n> (default <n>: first free);
                                                "-a COM5" puts the port under "Ports (COM & LPT)"
                                                (COM# renamed to COM5), "-a PortName=COM5" doesn't
          pair remove <n>|<n>-<m>|all...        remove pairs (rm 3 5-9: the pairs that exist in 5-9;
                                                "all" asks first unless --silent)
          port show <CNCxN>                     show all parameters of a port
          port set <CNCxN> <Key=Value>...       change port parameters
          port reset <CNCxN> [<Key>...]         reset parameters (all if none given) to defaults
          enable | disable                      enable / disable all com0com devices

          Shortcuts: add = pair add, rm = pair remove, ls = list, set = port set, show = port show

        Serial ports of other drivers (USB adapters, built-in ports, modems):
          serial [scan]                         list them all, including hidden ones (installed before but
                                                not plugged in now) and COM numbers reserved without a device
          serial remove <COMn|@id|hidden|unused>...
                                                remove hidden devices (as "devcon remove @id" does) and
                                                release unused COM numbers; connected devices are never removed.
                                                Ctrl+C stops after the current entry (the rest stays)

        Loopback ports (data and control lines come back to the same port):
          loopback add [<name>] [<Key=Value>...] [--id <n> | --count <n>] [--no-service]
                                                install a loopback port (default name COM#: Windows picks
                                                the number); installs/starts the loopback service;
                                                --count: several at once (COM9 --count 3 = COM9-COM11)
          loopback remove <n|name>...|all       remove loopback ports
          loopback list                         list loopback ports and whether they are echoed
          loopback run                          echo in the foreground instead of the service (Ctrl+C)
          loopback service install|uninstall|start|stop|status
                                                manage the loopback service (NewVirtualSerialLoopback)

          A loopback port is a pair: side A is the port applications open, with RTS looped to CTS and
          DTR to DSR and DCD by the driver (cts=lrts,dsr=ldtr,dcd=ldtr); side B is hidden
          (HiddenMode=yes) and the loopback service writes back everything it receives on it.

        Driver:
          driver install                        install the driver for pairs added with --no-update
          driver update                         force-update the driver from the INF directory
          driver reload                         restart all com0com devices (reload the driver)
          driver preinstall                     install device class and INF files only
          driver uninstall                      remove the loopback service, all pairs and the driver
          driver clean                          remove stale com0com INF files from %windir%\INF

        Names:
          names busy [<pattern>]                names already in use (wildcards * and ?)
          names friendly [--update]             show (and update) device friendly names

        Other:
          wait [[+]<sec>]                       wait for pending device installs (default: forever)
          version                               show version
          help [<topic>]                        help; topics: params, examples, options

        Options:
          -s, --silent           never prompt; take default answers (for scripts)
          -q, --quiet            only print results, not progress
          -w, --wait [+]<sec>    after the command wait for PnP to finish; '+' asks to keep waiting
          --inf-dir <dir>        directory with com0com.inf/.sys/.cat (default: program directory)
          --detail               show default values too
          --json                 machine readable output for list / port show / names busy / pair add
          --no-update            pair add: don't install the driver yet (run 'driver install' later)
          --no-fnames            don't update device friendly names
          --show-fnames          trace friendly name changes
          -o, --output <file>    append the output to <file>

        Exit codes: 0 ok, 1 failed or cancelled, 2 usage error, 3010 ok but reboot required.

        """;

    public const string Examples = """
        Examples:
          setupcn add -a COM5 -b COM6                 pair COM5 <-> COM6
          setupcn add 3                               pair CNCA3 <-> CNCB3 with default names
          setupcn add -a PortName=COM# -b COM#        let Windows assign COM numbers (Ports class)
          setupcn add -a COM7,EmuBR=yes --both EmuOverrun=yes
          setupcn set CNCA0 PortName=COM10 EmuBR=yes
          setupcn set CNCA0 RealPortName=COM12        rename a PortName=COM# port
          setupcn set CNCB0 cts=ropen dsr=!rdtr
          setupcn reset CNCA0 EmuBR                   EmuBR back to the driver default
          setupcn list --json
          setupcn rm 0
          setupcn -s --wait 30 add -a COM20 -b COM21  unattended install
          setupcn names busy COM?*
          setupcn loopback add COM9                   loopback port COM9 (data echoed by the service)
          setupcn loopback add EmuBR=yes              loopback port COM<n> with baud rate emulation
          setupcn loopback add COM100 --count 20      loopback ports COM100-COM119
          setupcn loopback rm COM9
          setupcn loopback rm all                     remove every loopback port
          setupcn rm 10-29                            remove pairs 10 to 29
          setupcn serial                              all serial ports, including hidden ones
          setupcn serial remove hidden unused         clean up hidden devices and unused COM numbers
          setupcn serial remove COM20                 remove the hidden device that had COM20

        Legacy setupc command mapping:
          install - -                    ->  add
          install 5 * *                  ->  add 5
          install PortName=COM2 PortName=COM4  ->  add -a COM2 -b COM4
          change CNCA0 EmuBR=yes         ->  set CNCA0 EmuBR=yes
          remove 0                       ->  rm 0
          list                           ->  list
          update / reload / uninstall    ->  driver update / driver reload / driver uninstall
          preinstall / infclean          ->  driver preinstall / driver clean
          install (no args)              ->  driver install
          busynames COM?*                ->  names busy COM?*
          listfnames / updatefnames      ->  names friendly / names friendly --update
          disable all / enable all       ->  disable / enable

        """;

    public static string For(string topic) => topic.ToLowerInvariant() switch
    {
        "params" or "parameters" or "port" or "set" => PortParameters.Help + "\n",
        "examples" or "example" or "legacy" => Examples,
        _ => Main,
    };
}
