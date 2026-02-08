using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace UDPclient
{
   
    public partial class MainWindow : Window
    {
        private TcpClient tcpClient;
        private NetworkStream tcpStream;
        private UdpClient udpClient;
        private CancellationTokenSource cancellationTokenSource;
        private string currentClientName;
        private List<string> onlineUsers = new List<string>(); 

        private const int UDP_PORT = 5001;
        private const string SERVER_IP = "127.0.0.1";
        private const int TCP_PORT = 5000;

        public MainWindow()
        {
            InitializeComponent();
            Connect();
          
            OnlineUsersListBox.ItemsSource = onlineUsers;
        }

        private async void Connect()
        {
            try
            {
                tcpClient = new TcpClient();
                await tcpClient.ConnectAsync(SERVER_IP, TCP_PORT);
                tcpStream = tcpClient.GetStream();

                udpClient = new UdpClient();
                udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

                cancellationTokenSource = new CancellationTokenSource();

        
                currentClientName = NewLoginTextBox.Text.Trim(); 
                if (string.IsNullOrEmpty(currentClientName))
                {
                    currentClientName = $"Клиент_{Guid.NewGuid().ToString().Substring(0, 4)}"; 
                    NewLoginTextBox.Text = currentClientName; 
                }

                CurrentLoginTextBlock.Text = currentClientName; 
                UpdateOnlineCounterAndList(true); 

           
                byte[] nameBytes = Encoding.UTF8.GetBytes($"LOGIN:{currentClientName}");
                await tcpStream.WriteAsync(nameBytes, 0, nameBytes.Length);

           
                SendUdpNotification($"{currentClientName} ONLINE");

             
                _ = Task.Run(ListenUdpAsync);
                _ = Task.Run(ReadMessagesAsync);

                AppendChat($"Добро пожаловать, {currentClientName}!");
                AppendChat("Подключен к серверу.");
            }
            catch (Exception ex)
            {
                AppendChat($"Ошибка подключения: {ex.Message}");
                CurrentLoginTextBlock.Text = "Ошибка";
            }
        }

        private async Task ListenUdpAsync()
        {
            var localEndpoint = new IPEndPoint(IPAddress.Any, UDP_PORT);
            try
            {
                udpClient.Client.Bind(localEndpoint);

                while (!cancellationTokenSource.Token.IsCancellationRequested)
                {
                    var result = await udpClient.ReceiveAsync();
                    string message = Encoding.UTF8.GetString(result.Buffer).Trim();
                    var remoteEndPoint = result.RemoteEndPoint;

                
                    if (remoteEndPoint.Address.ToString() == SERVER_IP) continue; 
                    if (message.Contains(currentClientName)) continue; 

                    Dispatcher.Invoke(() =>
                    {
                        if (message.EndsWith(" ONLINE"))
                        {
                            string userName = message.Replace("ONLINE", "").Trim();
                            if (userName != currentClientName && !onlineUsers.Contains(userName))
                            {
                                AppendChat($" → {userName} вошел в чат");
                                onlineUsers.Add(userName);
                                UpdateOnlineCounterAndList();
                            }
                        }
                        else if (message.EndsWith(" OFFLINE"))
                        {
                            string userName = message.Replace("OFFLINE", "").Trim();
                            if (onlineUsers.Contains(userName))
                            {
                                AppendChat($" ← {userName} покинул чат");
                                onlineUsers.Remove(userName);
                                UpdateOnlineCounterAndList();
                            }
                        }
                        
                    });
                }
            }
            catch (ObjectDisposedException) {  }
            catch (Exception ex)
            {
                if (!cancellationTokenSource.Token.IsCancellationRequested)
                {
                    Dispatcher.Invoke(() => AppendChat($"UDP ошибка: {ex.Message}"));
                }
            }
        }

        private async Task ReadMessagesAsync()
        {
            byte[] buffer = new byte[1024];
            try
            {
                while (tcpClient is { Connected: true } && !cancellationTokenSource.Token.IsCancellationRequested)
                {
                
                    var readTask = tcpStream.ReadAsync(buffer, 0, buffer.Length, cancellationTokenSource.Token);
                    int byteCount = await readTask;

                    if (byteCount == 0)
                    {
                  
                        Dispatcher.Invoke(() =>
                        {
                            AppendChat("Соединение с сервером потеряно.");
                            NotifyServerDisconnected();
                        });
                        break;
                    }

                    string message = Encoding.UTF8.GetString(buffer, 0, byteCount).Trim();
                    Dispatcher.Invoke(() => ProcessIncomingMessage(message));
                }
            }
            catch (OperationCanceledException) {  }
            catch (IOException) 
            {
                Dispatcher.Invoke(() =>
                {
                    if (!cancellationTokenSource.Token.IsCancellationRequested)
                    {
                        AppendChat("Ошибка сети при чтении сообщений.");
                        NotifyServerDisconnected();
                    }
                });
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    if (!cancellationTokenSource.Token.IsCancellationRequested)
                    {
                        AppendChat($"Ошибка чтения: {ex.Message}");
                        NotifyServerDisconnected();
                    }
                });
            }
        }

        
        private void ProcessIncomingMessage(string message)
        {
            if (message.StartsWith("[SYSTEM]")) 
            {
                string systemData = message.Substring(8).Trim();
                if (systemData.StartsWith("USERS:")) 
                {
                    var users = systemData.Substring(6).Trim().Split('|').ToList();
                
                    users.Remove(currentClientName);
                    onlineUsers.Clear();
                    onlineUsers.AddRange(users);
                    UpdateOnlineCounterAndList();
                }
                else if (systemData.StartsWith("LOGIN_CHANGED:")) 
                {
                    var parts = systemData.Substring(14).Trim().Split("->");
                    if (parts.Length == 2)
                    {
                        string oldLogin = parts[0].Trim();
                        string newLogin = parts[1].Trim();
                        if (onlineUsers.Contains(oldLogin))
                        {
                            onlineUsers.Remove(oldLogin);
                            onlineUsers.Add(newLogin);
                            AppendChat($"🔄 {oldLogin} → {newLogin}");
                            UpdateOnlineCounterAndList();
                        }
                       
                        if (currentClientName == oldLogin)
                        {
                            currentClientName = newLogin;
                            CurrentLoginTextBlock.Text = currentClientName;
                            NewLoginTextBox.Text = currentClientName; 
                            AppendChat($"Ваш логин изменен на: {currentClientName}");
                        }
                    }
                }
                else if (systemData.StartsWith("USER_ONLINE:")) 
                {
                    string newUser = systemData.Substring(12).Trim();
                    if (!onlineUsers.Contains(newUser))
                    {
                        onlineUsers.Add(newUser);
                        AppendChat($"🟢 {newUser} вошел в чат");
                        UpdateOnlineCounterAndList();
                    }
                }
                else if (systemData.StartsWith("USER_OFFLINE:")) 
                {
                    string offlineUser = systemData.Substring(13).Trim();
                    if (onlineUsers.Contains(offlineUser))
                    {
                        onlineUsers.Remove(offlineUser);
                        AppendChat($"🔴 {offlineUser} покинул чат");
                        UpdateOnlineCounterAndList();
                    }
                }
               
            }
            else
            {
            
                AppendChat(message);
            }
        }

        
        private void SendUdpNotification(string message)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(message);
                var serverEndpoint = new IPEndPoint(IPAddress.Parse(SERVER_IP), UDP_PORT);

                udpClient.SendAsync(data, data.Length, serverEndpoint);
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                AppendChat($"UDP отправка ошибка: {ex.Message}");
            }
        }

 
        private async Task SendTcpMessage(string message) 
        {
            if (tcpStream == null || !tcpClient.Connected)
            {
                AppendChat("Ошибка: Нет активного TCP соединения.");
                return; 
            }
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(message);
                await tcpStream.WriteAsync(data, 0, data.Length); 
                                                                  
            }
            catch (Exception ex)
            {
                AppendChat($"Ошибка отправки TCP: {ex.Message}");

                NotifyServerDisconnected(); 
            }
        }

        private async void ChangeLogin_Click(object sender, RoutedEventArgs e)
        {
            string newLoginAttempt = NewLoginTextBox.Text.Trim();
            if (string.IsNullOrEmpty(newLoginAttempt))
            {
                MessageBox.Show("Пожалуйста, введите новый логин.", "Пустой логин", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (newLoginAttempt == currentClientName)
            {
                MessageBox.Show("Новый логин совпадает с текущим.", "Логин не изменен", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

           
            string command = $"/change_login {newLoginAttempt}";
            await SendTcpMessage(command); 
        }

     
        private void UpdateOnlineCounterAndList(bool isFirstConnect = false)
        {
            if (isFirstConnect)
            {
                onlineUsers.Clear();
                onlineUsers.Add(currentClientName); 
            }

            OnlineCounterText.Text = $"Онлайн: {onlineUsers.Count}";
     
            OnlineUsersListBox.ItemsSource = null;
            OnlineUsersListBox.ItemsSource = onlineUsers;
        }


        private void AppendChat(string message)
        {
            ChatTextBox.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
            ChatTextBox.ScrollToEnd();
        }

       
        private void SendButton_Click(object sender, RoutedEventArgs e)
        {
            string message = MessageTextBox.Text.Trim();
            if (string.IsNullOrEmpty(message)) return;

            if (message.StartsWith("/login ")) 
            {

                SendTcpMessage(message);
                MessageTextBox.Clear();
            }
            else
            {
                SendTcpMessage(message);
            }
        }


        private void MessageTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) 
            {
                SendButton_Click(null, null);
                e.Handled = true;
            }
     
        }

        
        protected override void OnClosed(EventArgs e)
        {
            cancellationTokenSource?.Cancel(); 

         
            if (tcpClient != null && tcpClient.Connected)
            {
                try
                {
                    
                    byte[] disconnectBytes = Encoding.UTF8.GetBytes("/disconnect"); 
                    if (tcpStream != null)
                    {
                        tcpStream.Write(disconnectBytes, 0, disconnectBytes.Length);
                    }
                }
                catch {  }
            }
         
            if (!string.IsNullOrEmpty(currentClientName))
            {
                SendUdpNotification($"{currentClientName} OFFLINE");
            }

           
            tcpStream?.Close();
            tcpClient?.Close();
            udpClient?.Close();

            base.OnClosed(e);
        }

        
        private void NotifyServerDisconnected()
        {
  
            cancellationTokenSource?.Cancel();

       
            CurrentLoginTextBlock.Text = "Оффлайн";
            OnlineCounterText.Text = "Онлайн: 0";
            onlineUsers.Clear();
            OnlineUsersListBox.ItemsSource = null; 

         
            MessageTextBox.IsEnabled = false;
            SendButton.IsEnabled = false;
            NewLoginTextBox.IsEnabled = false;
            ChangeLoginButton.IsEnabled = false;

            AppendChat("Соединение с сервером потеряно. Попытка переподключения через 5 секунд...");

    
            var reconnectTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            reconnectTimer.Tick += async (sender, args) =>
            {
                reconnectTimer.Stop();
        
                ResetUIForReconnect();
                await Task.Delay(100); 
                Connect();
            };
            reconnectTimer.Start();
        }

        
        private void ResetUIForReconnect()
        {
            MessageTextBox.Clear();
            MessageTextBox.IsEnabled = true;
            SendButton.IsEnabled = true;
            NewLoginTextBox.IsEnabled = true;
            ChangeLoginButton.IsEnabled = true;
            ChatTextBox.Clear();
            AppendChat("Попытка переподключения...");
        }
    }

}