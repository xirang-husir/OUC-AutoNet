# OUC-AutoNet

[简体中文](./README.md) | **English**

This project development aims to resolve the issues under such circumstances:

After a remote restart, a lab PC can sit at the Windows sign-in screen while its remote access software is offline. OUC-AutoNet connects to your chosen Ocean University of China (OUC) Wi-Fi network at startup, before anyone signs in. It runs on Windows 10 and 11 PCs with a Wi-Fi adapter.

## Set up

On the lab PC, choose **Code → Download ZIP** on GitHub and extract it once, or clone the repository with `git clone`.

1. Double-click **OUC-AutoNet-Setup.exe** in the project root. Select **Yes** at the Windows permission prompt. If the PC has several Wi-Fi adapters, choose the one you use on campus.
2. Choose the network the PC should join at startup. If both normally give you internet access, check what happens when this adapter reconnects.
   - **OUC-AUTO** (default) uses OUC's device binding. The first time you connect with this adapter, sign in once on the university's portal. Disconnect and reconnect. If you can then open a website outside OUC without signing in again, choose this option. Setup requires no campus password in this mode.
   - **OUC-WIFI** uses a web login. Select the campus where the PC is located and enter your campus network username and password. At startup, the tool joins OUC-WIFI and checks internet access. It submits your credentials to that campus's portal only when a login is needed.
3. Click **保存配置 (Save settings)**. When **配置完成 (Setup complete)** appears, you can close the window or select **Yes** to test the connection and see the result. The test may switch the PC's current Wi-Fi, so run the first test while you're at the PC.
4. Set your remote access software to start with Windows and enable unattended access. Before leaving the lab, restart the PC, leave it at the Windows sign-in screen, and try connecting from another device.

## Campus sign-in pages

OUC's Network and Information Center lists OUC-WIFI web login for metered plans and OUC-AUTO device binding for unlimited monthly plans. Its guide, published on 1 November 2026, lists the addresses below in attachment 1, section III(a), step 2 of the phone and tablet instructions. Section III(b) describes first-time binding. [Official guide page](https://nic.ouc.edu.cn/2018/0116/c4693a167344/page.htm) · [Attachment 1 (Word, in Chinese)](https://nic.ouc.edu.cn/_upload/article/files/5e/3e/324fa15a4282a621d005ee1473df/10346363-6633-42ef-89dc-103223c89685.docx)

| Campus where the PC is located | University sign-in page |
| --- | --- |
| Laoshan, Yushan, Fushan | [wxrz.ouc.edu.cn](https://wxrz.ouc.edu.cn/) |
| West Coast | [xha.ouc.edu.cn](https://xha.ouc.edu.cn/) |

OUC recognizes a bound Wi-Fi adapter by its MAC address. If OUC-AUTO keeps prompting for a login after binding, check whether **Random hardware addresses** is set to **Change daily** for this network in Windows. If so, you can turn it off and bind the adapter again.

## Change or remove the setup

To change the Wi-Fi, campus, or password, run **OUC-AutoNet-Setup.exe** again and save. To remove the setup, double-click **OUC-AutoNet-Remove.exe** and approve the Windows permission prompt. It stops and removes the tool's startup task, saved credentials, and installed files. Windows manages your existing Wi-Fi profiles, and OUC manages device bindings. If you use a metered plan and want to end your session, select **Logout** on your campus sign-in page.

After setup, you can move or delete the project folder. The program is installed in `%ProgramFiles%\OUC-AutoNet`. The setup window and `last-run.txt` in that folder show the most recent connection result. By default, each attempt waits up to 25 seconds for Wi-Fi, and each network request has an 8-second timeout. If the network is still starting, the tool retries after 60 seconds. It exits once external internet access is confirmed. If the portal rejects a login, the tool records that result and stops the current run.

## Rebuild from source

OUC-AutoNet builds and runs independently. To recompile the two executables, run `build.cmd` from the project root. It uses the .NET Framework compiler included with Windows. Defaults are in `src/Settings.cs`.

## Related projects

- OUNet is an OUC campus network connection tool. Its web sign-in flow served as a reference for this project. [Project on GitHub](https://github.com/JieShenAI/OUNet)
- OUC_Campus_Network provides a Windows sign-in tool and OpenWrt scripts. Its guides explain how multi-WAN aggregation can improve total throughput across concurrent downloads. [Project on GitHub](https://github.com/jiange6666/OUC_Campus_Network)
