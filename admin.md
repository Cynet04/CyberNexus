
## 1. Clone
- `cd ~/Desktop`
- `git clone https://github.com/s4ntrx/CyberNexus.git`
- `cd CyberNexus`

## 2. Install .NET 10 SDK (don't press Ctrl+C, wait for the prompt)
- `wget https://dot.net/v1/dotnet-install.sh -O dotnet-install.sh`
- `chmod +x dotnet-install.sh`
- `./dotnet-install.sh --channel 10.0`
- `echo 'export DOTNET_ROOT=$HOME/.dotnet' >> ~/.bashrc`
- `echo 'export PATH=$HOME/.dotnet:$HOME/.dotnet/tools:$PATH' >> ~/.bashrc`
- `source ~/.bashrc`
- `dotnet --version`        # must start with 10.

## 3. Build
`dotnet build`
###   IF error CS4008 "Cannot await 'void'" in NetworkScanner.cs:
- `sed -i 's/ping\.SendAsync(/ping.SendPingAsync(/' src/CyberNexus.Server/Services/NetworkScanner.cs`
- `dotnet build`

## 4. Find your LAN IP (ignore 172.x Docker addresses)
- `hostname -I`

## 5. Run the server (keep this terminal open)
- `dotnet run --project src/CyberNexus.Server --urls "http://0.0.0.0:5080"`
###   First run prints the agent token + admin password: save them.

## 6. Firewall
- `sudo ufw status`
###   IF active:
- `sudo ufw allow from 192.168.100.0/24 to any port 5080 proto tcp`
###   IF inactive: nothing to do

# 7. Open the dashboard in a browser
   On the server: `http://localhost:5080`
   From other devices: http://<SERVER-IP>:5080
   Never browse to 0.0.0.0.
   IF ERR_PROXY_CONNECTION_FAILED:
`gsettings set org.gnome.system.proxy mode 'none'`
   or: `pkill -f brave && brave-browser --no-proxy-server http://<SERVER-IP>:5080`
   IF you want to test the server without the browser:
- `curl -I --noproxy '*' http://localhost:5080`     # 200 OK = server is fine

## 8. Log in as admin, then change the password under Admins

## 9. Agent (on each client), in a second terminal
   Edit src/CyberNexus.Agent/appsettings.json:
     "ServerUrl": "http://<SERVER-IP>:5080"
     "Token": "<contents of src/CyberNexus.Server/data/agent-token.txt>"
`dotnet run --project src/CyberNexus.Agent`
