# USB Focus Control manual

**For the USB_Focus v.2 motor focuser**, the telescope focuser controller with the red IN and OUT buttons, and its gear motor. If your hardware looks like this, this program is for you.

<div class="pics"><img src="motor.png" alt="USB_Focus gear motor with its 9-pin plug" height="230"> <img src="controller.png" alt="USB_Focus v.2 controller with IN and OUT buttons" height="230"></div>

USB Focus Control moves the focuser from your computer. You can use its own window, or any imaging software that supports ASCOM, such as N.I.N.A.

## Contents

1. [What this is, and why it exists](#what-this-is-and-why-it-exists)
2. [What you need](#what-you-need)
3. [Quick start](#quick-start)
4. [Limits (optional)](#limits-optional)
5. [The window, item by item](#the-window-item-by-item)
6. [What each setting does](#what-each-setting-does)
7. [How backlash compensation works](#how-backlash-compensation-works)
8. [Focusing with your imaging software](#focusing-with-your-imaging-software)
9. [The buttons and the focus knob](#the-buttons-and-the-focus-knob)
10. [If something goes wrong](#if-something-goes-wrong)
11. [Update, remove, settings and logs](#update-remove-settings-and-logs)
12. [Technical details](#technical-details)

## What this is, and why it exists

**What the system was.** USB_Focus is a motorized focuser for telescopes, created by Vincent Auvray and sold through his website, usb-foc.us. A gear motor turns the telescope's focus knob. A small controller box runs the motor, and connects to the computer by USB. The box has IN and OUT buttons for moving by hand, and it can read a temperature probe. It came with a Windows program and an ASCOM driver, which let imaging software focus automatically.

**What happened.** The website is gone, and the software is no longer maintained. The last ASCOM driver, version 2.64, dates from 2016. The controllers themselves still work well, but owners were left with old software, no downloads and no support.

**Why this was made.** To keep good hardware in use. USB Focus Control is a new program, written from scratch. It replaces both the original program and the original driver, and it is free and open source, so it can't disappear in the same way.

**Who made what.** The credit for the USB_Focus controller and its original software belongs to Vincent Auvray. This is an independent project. It is not made or supported by him.

### What it does better than the original driver

These points come from studying driver 2.64 and testing with a real focuser.

| Original driver 2.64 | USB Focus Control |
| --- | --- |
| A short USB dropout ended the connection for good | Waits, and reconnects by itself |
| If the position could not be read, it reported the last known one as if it were current | Reports an error instead of an old position |
| Sent a long move as one command and did not check where it ended | Moves in small sections and checks each one |
| Could report that a move was finished while the motor was still turning | Waits until the focuser confirms it |
| Reported that the focuser had stopped before that was certain | Waits for the stop to be confirmed |
| Had only zero and a maximum | Optional inner and outer limits |
| Left out backlash compensation near the ends without saying so | Uses as much as fits and tells you |
| Ignored temperatures below -20 °C | Reads them |

## What you need

- A **USB_Focus v.2** controller with its motor and its power supply. Other versions have not been tested.
- **Windows 10** (version 1903 or later) or **Windows 11**.
- For use with imaging software, the free **ASCOM Platform** from [ascom-standards.org](https://ascom-standards.org). Without it, the program's own window still works.

There is nothing else to install. The program and its ASCOM driver are two files, about 170 KB together. The program uses **.NET Framework 4.8**, which is already part of Windows.

## Quick start

1. Plug in the focuser's power and its USB cable.
2. Run **USB-Focus-Control-Setup.exe**. If Windows asks for permission, choose **Yes**.
3. In your imaging software, choose the focuser **USB Focus Control**. If it isn't in the list, refresh the list or restart the software.
4. Click the **settings** icon, usually a gear. A small box opens. Leave the COM port on **Automatic**, or choose the port yourself, and click **OK**.
5. Click the **power** button, or **Connect**. The USB Focus Control window opens and shows the position.

You can now move the focuser, from that window or from your imaging software. From now on, only step 5 is needed. You never have to start USB Focus Control first.

**Higher numbers move the drawtube out. Lower numbers move it in.** If yours goes the wrong way, tick or untick **Reverse rotation** (see [the settings](#stored-in-the-focuser)).

### Without imaging software

Open **USB Focus Control** from the Start menu. Leave the port on **Automatic** and click **Connect**.

### Closing it

- **Opened by your imaging software:** disconnect the focuser there. The window closes by itself.
- **Opened by you:** click **Close** at the top right and confirm.

The X in the corner only minimizes the window, so a stray click can't end your session.

## Limits (optional)

**You don't have to set limits.** Everything works without them. They are there only for safety: they stop the program from driving the drawtube into the end of its travel, where the motor would strain and lose count of its position.

They are worth the two minutes if the telescope will run unattended. Until you set them, watch the drawtube when you move near either end.

To set them:

1. Connect, and move **in** until the drawtube is close to its inner end, but not touching.
2. Click **Use current** beside **Inner limit**.
3. Move **out** as far as you want to allow. Click **Use current** beside **Outer limit**.
4. Click **Save**.

You can set only one of the two. To remove a limit, empty its box and click **Save**.

**With limits set, the program also watches over them.** If the focuser's count changes while it was disconnected, or its direction is changed, the limits may no longer match the drawtube. Moves then wait until you have looked at the drawtube and clicked **I checked the drawtube, allow moves**. Without limits, this never happens.

## The window, item by item

<img src="window.png" alt="The USB Focus Control window" width="100%">

### Top row

| Item | What it does |
| --- | --- |
| Text beside the name | Says whether it is connected, on which port, and whether imaging software is using it too |
| Port list | **Automatic** finds the controller by its USB identity, so nothing is ever sent to another device. Choose a COM port only if that fails |
| **Connect** / **Disconnect** | Takes or releases the focuser |
| **Close** | Ends the program, after asking. While imaging software is connected, disconnect there first |

### Moving

| Item | What it does |
| --- | --- |
| Large number | The focuser's position, in steps |
| Line below it | The allowed range, or where it is moving to |
| **In** and **Out** 10, 100, 1000 | Move by that many steps from where it is now |
| Position box and **Go** | Moves to an exact position. Pressing Enter does the same |
| **Stop** | Stops within about 100 steps. For the next 15 seconds, moves from imaging software are refused, so it can't start again at once |
| **Ignore limits** | Appears only when limits are set. In and Out may then pass them, at most 100 steps a click. It is for finding the ends of travel again, and it turns itself off after a minute without a move |
| Temperature | From the controller's own probe. It is for your information and never moves the focuser |

**Why the number jumps.** The controller reports its position only when it stops. So the program makes long moves in sections of at most 100 steps and checks each one. The number climbs in jumps, and about every half minute it can pause for a second or more, because this controller regularly stops answering for a moment. Both are normal. A move that your imaging software asks for at that moment waits, and starts as soon as the controller answers.

### Messages

News appears in a bar above the position. **OK** closes an error. If moves are waiting for you to check the drawtube, the bar says why.

## What each setting does

Nothing changes until you click **Save** or **Save to focuser**.

### Limits and movement

These are kept on this PC.

**Inner limit** and **Outer limit** (optional, not set at first). The furthest in and out that any move may go, whether it comes from this window or from imaging software. See [Limits](#limits-optional).

**Step size** (not set at first). How far one step moves the drawtube, in microns. It does not change how the motor moves. It only tells your imaging software the scale, which some programs use to suggest autofocus settings. If you leave it empty, everything still works. See [Measuring the step size](#measuring-the-step-size).

**Backlash compensation** (on). Makes every move finish in the same direction, so the slack in the gears is always taken up the same way. Leave it on. Turn it off only if your imaging software has to do this itself. Never use both.

**Backlash** (400 steps). How far a move goes past the target before coming back. See [How backlash compensation works](#how-backlash-compensation-works).

**Final movement** (In). The direction in which every move finishes.

- **In** suits most telescopes. When the telescope points up, moving in lifts the camera. Its weight then keeps the gears pressed together, so nothing can slip.
- **Out** is right if the weight pulls the other way.

After changing it, run autofocus again.

### Stored in the focuser

These are kept in the controller itself, so they stay when you use another PC. The program shows what is in there.

**Speed.** How fast the motor turns. A stepper motor has more force when it turns slowly. If it is too fast for the load, it clicks or stalls and loses count, and the position is then wrong.

| Speed | When to use it |
| --- | --- |
| Average | The fastest. For a light camera and a focuser that turns easily |
| Slow | The safe choice. For a heavier camera, a stiff focuser or cold nights |
| Ultra slow | If Slow still clicks or stalls |

Slower only means that moves take longer. It does not change positions, limits or step size.

**Reverse rotation.** Swaps the motor's direction. Which way is right depends on which side of the focuser the motor is mounted. Set it so that higher numbers move the drawtube out, because autofocus and the In and Out buttons in the window rely on that.

**Half steps.** The motor can turn in full steps or in half steps.

- **On (recommended).** Each step is half as big, so focus can be set twice as finely, and the motor runs more smoothly and quietly. One turn of the USB_Focus gear motor is about 8000 half steps.
- **Off.** About 4000 larger steps to a turn, with slightly more force. Use it only if your focuser's full travel needs more than 65535 half steps, which is the highest number the controller can count to, or if the motor stalls even on Ultra slow.

When you switch it, set your limits again if you use them. The program adjusts the step size by itself. With half steps off, also halve the backlash, to about 200.

**Max position.** The controller's own top limit, 65535 at most. It is separate from your outer limit. Keep it above that limit, or leave it at 65535.

### Measuring the step size

You need a ruler, or better, calipers.

1. Set **Half steps** the way you will use it.
2. Move 2000 steps in one direction first. This takes up the slack in the gears.
3. Measure how far out the drawtube is.
4. Move another 2000 steps in the same direction and measure again.
5. Divide the difference in millimetres by 2. That is the step size in microns.

For example, if 2000 steps moved the drawtube 5 mm, the step size is 5 ÷ 2 = 2.5 microns.

**Why divide by 2?** Because you moved 2000 steps, and 1 mm is 1000 microns: 5 mm is 5000 microns, and 5000 ÷ 2000 is 2.5. It has nothing to do with half steps, and it is the same with half steps on or off.

## How backlash compensation works

**The problem.** Gears have a little slack. When the motor changes direction, it first turns through that slack, and the drawtube does not move. The number on screen changes, but the focus doesn't. So the same position, reached from two different sides, gives two slightly different focus points.

**The solution.** Every move finishes in the same direction. If the target lies the other way, the program goes past it first and then comes back. The slack is then always on the same side.

With backlash at 400 and the final movement set to In:

- **5000 to 7000:** goes out to 7400, then in to 7000.
- **7000 to 5000:** goes straight to 5000, because it is already moving in.
- **The first move after connecting, or after using the IN and OUT buttons:** even a short inward move may go out first, to be sure.

If there isn't enough room before a limit, it goes as far as the limit and tells you.

**Why 400?** The slack between the USB_Focus motor and the drawtube is believed to be about 175 half steps. It can differ with the coupling and the focuser. The setting has to be larger than the slack. If it is too small, moves stop short and nothing shows it. If it is too large, a move only takes a moment longer. So the default is more than twice the expected slack.

## Focusing with your imaging software

**Turn off your imaging software's own backlash compensation**, or set it to 0. USB Focus Control already does it.

### Find focus the first time

1. Point at a bright star and take 2-second exposures in a loop.
2. Start near the outer end and move in, a few hundred steps at a time. The star gets smaller as you approach focus.
3. When it starts to grow again, go back to where it was smallest.
4. Repeat with smaller moves around that position.
5. Write the position down.

### Autofocus

Move to the position you wrote down and run autofocus. These are starting points, to adjust after your first run. The names differ between programs.

| Setting | Start with |
| --- | --- |
| Backlash compensation | Off, or 0 |
| Step size between exposures | 40 steps |
| Exposures on each side of focus | 4 |

The stars in the outermost exposures should be clearly out of focus, about two to three times as large as at best focus. If they aren't, use a larger step between exposures. If you use limits, leave room for this inside them.

## The buttons and the focus knob

**The IN and OUT buttons on the controller** still work. The number on screen updates when you let go. They don't know your limits, so watch the drawtube. Don't use them while the program is moving the focuser.

**Don't turn the focus knob by hand while the motor is attached.** The controller can't sense it, so the position no longer matches the drawtube. If it happens, find focus again, and set your limits again if you use them.

**Set the drawtube tension** so that the camera doesn't slip, but no tighter. Too much tension makes the motor stall.

## If something goes wrong

| What you see | What to do |
| --- | --- |
| No USB_Focus found | Check the USB cable. Close the old USB_Focus program. Then choose the COM port yourself, in the settings box or at the top of the window |
| The port is in use by another program | Close the old USB_Focus program, and make sure the old driver isn't connected in your imaging software |
| Your imaging software says it can't load or create the driver | Close your imaging software and run this setup again. It checks that the driver loads, and tells you if it doesn't |
| It connects, but the motor doesn't turn | Check the focuser's power supply. USB alone may not be enough to turn the motor |
| Lost the USB connection | It reconnects by itself. If it doesn't, check the cable, then click **Connect** |
| The connection was lost during a move | Wait until it is back, then send the move again |
| The focuser stopped at one position instead of another | Send the move again. If it happens often, look for something blocking the drawtube, or use a slower speed |
| The focuser isn't in your imaging software's list | Install the ASCOM Platform, then run this setup again. Then restart your imaging software |
| Moves from imaging software are refused | Read the message in the window. After **Stop**, wait 15 seconds |
| The position is outside your limits | Tick **Ignore limits** and use In or Out to come back |
| The count went to nearly zero by itself | The controller was reset, for example by a power cut. Find focus again, and set your limits again if you use them |
| The motor clicks, buzzes or stalls | Click **Stop**. Try a slower speed or less drawtube tension. Then find focus again, because the count may be off |

If a problem stays, look at the log for that day (see below). It records everything the program and the controller said to each other.

## Update, remove, settings and logs

**Update.** Close your imaging software and USB Focus Control, then run the new setup. It keeps your settings. If a setting can't be used by the new version, the setup shows what it is now and what it will become, and nothing changes until you agree. You can also choose to start fresh with the defaults. A copy of the old settings is kept.

**Remove.** Open Windows **Settings > Apps > Installed apps**, find **USB Focus Control** and choose **Uninstall**. Your settings stay unless you tick the box to delete them.

**"Windows protected your PC".** The setup isn't digitally signed, because certificates cost money every year. Windows may therefore warn you. Choose **More info**, then **Run anyway**. To be sure that your copy is genuine, compare its SHA-256 with the one published beside the download.

**Settings and logs** are in `%LOCALAPPDATA%\USB Focus Control`. Paste that into the address bar of File Explorer. There is one log a day, and the last two weeks are kept.

## Technical details

- **Size:** a program of about 150 KB and a driver file of about 20 KB, written in C#.
- **.NET:** .NET Framework 4.8, part of Windows 11 and of Windows 10 since version 1903.
- **ASCOM:** a focuser driver (IFocuserV3). Imaging software loads the small driver file, which starts the program with the window and talks to it directly. It works with 32-bit and 64-bit imaging software, and several programs can use the focuser at once.
- **ASCOM compliant:** it passes ASCOM's official conformance checker, ConformU 4.6, with no errors, warnings or issues. The check ran against a simulated controller.
- **Tested with** a USB_Focus v.2 controller and gear motor on Windows 11, with N.I.N.A. 3.2, including autofocus runs.
- **Network:** none. It uses no network, no internet and no web pages, and needs no firewall rule.
- **Rights:** the setup asks for administrator rights once, to register the ASCOM driver for the whole PC. The program itself runs without them.
- **Name for scripts:** `ASCOM.USBFocusControl.Focuser`
- **Try it without a focuser:** run `"USB Focus Control.exe" --simulate`. It keeps separate settings.

USB Focus Control is free and open source under the MIT license. It comes without warranty. If you leave a telescope unattended, set limits first.
