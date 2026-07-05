
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Newtonsoft.Json;
using RestSharp;
using UglyToad.PdfPig;
using System.IO;

namespace SimpleChat
{
    public partial class MainWindow : Window
    {
        private readonly OpenAIEmbeddingClient _embeddingClient;
        private readonly OpenAIChatClient _chatClient;
        private readonly string filePath = "embeddingData.txt";

        public MainWindow()
        {
            InitializeComponent();
            string openAIKey =Environment.GetEnvironmentVariable("OPENAI_API_KEY");// OpenAI API 
            _embeddingClient = new OpenAIEmbeddingClient(openAIKey);
            _chatClient = new OpenAIChatClient(openAIKey);
            ProcessPdfAndSaveEmbedding();
        }
        //PDFを処理して、インベディングを保存する
        private void ProcessPdfAndSaveEmbedding()
        {
            string pdfPath = "C:\\Chatbot\\ANWサンプルマニュアル.pdf"; //使用するpdfファイルのパスを入力してください
            try
            {
                string extractedText = PdfProcessor.ExtractTextFromPdf(pdfPath);
                var chunks = SplitTextIntoChunks(extractedText, 300);
                
                foreach (var chunk in chunks)
                {
                    List<float> embedding = _embeddingClient.GetEmbedding(chunk);
                    SaveEmbeddingToFile(Guid.NewGuid().ToString(), embedding, chunk);
                }
                MessageBox.Show("PDFデータを読み取ります。");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"An error occurred: {ex.Message}");
            }
        }
        //ボタンクリックする際メッセージ
        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            string userInput = InputBox.Text;

            if (string.IsNullOrWhiteSpace(userInput)) return;

            if (!IsValidInput(userInput))
            {
                Dispatcher.Invoke(() => AddMessageToChatBox(userInput, "質問を理解できませんでした。もう一度入力してください。"));
                return;
            }

            try
            {
                List<float> questionEmbedding = await Task.Run(() => _embeddingClient.GetEmbedding(userInput));
                string similarText = SearchSimilarEmbeddings(questionEmbedding);
                string botResponse = !string.IsNullOrEmpty(similarText)
                    ? await Task.Run(() => _chatClient.GetChatResponse($"{similarText}\n\nUser: {userInput}"))
                    : "関連する内容が見つかりませんでした。";

                Dispatcher.Invoke(() => AddMessageToChatBox(userInput, botResponse));
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => AddMessageToChatBox(userInput, $"エラーが発生しました: {ex.Message}"));
            }
        }
        private bool IsValidInput(string input)
        {
            // 短すぎたり、特殊文字のみの場合は有効ではないと判断
            if (input.Length < 2 || input.All(c => char.IsSymbol(c) || char.IsPunctuation(c)))
            {
                return false;
            }
            return true;
        }
            //メッセージ追加
            private void AddMessageToChatBox(string userInput, string botResponse)
        {
            var document = ChatBox.Document ?? new FlowDocument();
            var userBubbleBackground = (Brush)new BrushConverter().ConvertFromString("#36393F");

            document.Blocks.Add(CreateBubble(userInput, TextAlignment.Right, Brushes.White, userBubbleBackground));
            document.Blocks.Add(CreateBubble(botResponse, TextAlignment.Left, Brushes.Black, Brushes.Transparent, false));

            ChatBox.Document = document;
            InputBox.Clear();
            ChatBox.ScrollToEnd();
        }
        //テキスト ブロックを吹き出しで作成
        private Block CreateBubble(string text, TextAlignment alignment, Brush foreground, Brush background, bool hasBorder = true)
        {
            background ??= Brushes.Transparent;
            return new BlockUIContainer(new Border
            {
                Background = background,
                BorderBrush = hasBorder ? Brushes.Black : Brushes.Transparent, 
                BorderThickness = hasBorder ? new Thickness(1) : new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(5),
                Child = new TextBlock
                {
                    Text = text,
                    TextAlignment = alignment,
                    Foreground = foreground,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(5),
                    Padding = new Thickness(10)
                }
            });
        }

        //テキストを一定のチャンクで割る
        private IEnumerable<string> SplitTextIntoChunks(string text, int chunkSize = 300)
        {
            for (int i = 0; i < text.Length; i += chunkSize)
            {
                yield return text.Substring(i, Math.Min(chunkSize, text.Length - i));
            }
        }
        //エンベディングをファイルに保存
        private void SaveEmbeddingToFile(string documentId, List<float> embedding, string text)
        {
            using (StreamWriter file = new StreamWriter(filePath, true))
            {
                string embeddingData = JsonConvert.SerializeObject(new
                {
                    DocumentId = documentId,
                    Embedding = embedding,
                    Text = text
                });
                file.WriteLine(embeddingData);
            }
        }
        //ファイルからエンベディングを呼び出す
        private Dictionary<string, (List<float> embedding, string text)> LoadEmbeddingsFromFile()
        {
            var embeddingStore = new Dictionary<string, (List<float>, string)>();

            if (File.Exists(filePath))
            {
                using (StreamReader file = new StreamReader(filePath))
                {
                    string line;
                    while ((line = file.ReadLine()) != null)
                    {
                        var data = JsonConvert.DeserializeObject<dynamic>(line);
                        string documentId = data.DocumentId;
                        List<float> embedding = data.Embedding.ToObject<List<float>>();
                        string text = data.Text;
                        embeddingStore[documentId] = (embedding, text);
                    }
                }
            }

            return embeddingStore;
        }
        //エンディング類似度検索
        private string SearchSimilarEmbeddings(List<float> queryEmbedding)
        {
            var embeddingStore = LoadEmbeddingsFromFile();
            string bestMatch = "";
            float bestSimilarity = float.MinValue;

            foreach (var entry in embeddingStore)
            {
                float similarity = CalculateCosineSimilarity(entry.Value.embedding, queryEmbedding);
                if (similarity > bestSimilarity)
                {
                    bestSimilarity = similarity;
                    bestMatch = entry.Value.text;
                }
            }

            return bestMatch;
        }
        //コサイン類似度計算
        private float CalculateCosineSimilarity(List<float> a, List<float> b)
        {
            float dotProduct = 0, magnitudeA = 0, magnitudeB = 0;

            for (int i = 0; i < a.Count; i++)
            {
                dotProduct += a[i] * b[i];
                magnitudeA += a[i] * a[i];
                magnitudeB += b[i] * b[i];
            }

            magnitudeA = (float)Math.Sqrt(magnitudeA);
            magnitudeB = (float)Math.Sqrt(magnitudeB);

            return dotProduct / (magnitudeA * magnitudeB);
        }
        
        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                this.DragMove();
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void RestoreButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Normal;
        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }

    
}

    //OpenAIエンディング
    public class OpenAIEmbeddingClient
    {
        private readonly string _apiKey;
        private readonly RestClient _client;

        public OpenAIEmbeddingClient(string apiKey)
        {
            _apiKey = apiKey;
            _client = new RestClient("https://api.openai.com/v1/embeddings");
        }

        public List<float> GetEmbedding(string text)
        {
            var request = new RestRequest("", Method.Post);
            request.AddHeader("Content-Type", "application/json");
            request.AddHeader("Authorization", $"Bearer {_apiKey}");

            var requestBody = new { model = "text-embedding-ada-002", input = text };
            request.AddJsonBody(requestBody);

            var response = _client.Execute(request);
            var jsonResponse = JsonConvert.DeserializeObject<dynamic>(response.Content ?? "{}");

            var embedding = new List<float>();
            foreach (var value in jsonResponse?.data[0]?.embedding)
            {
                embedding.Add((float)value);
            }

            return embedding;
        }
    }

    
//PDF処理
    public static class PdfProcessor
    {
        public static string ExtractTextFromPdf(string pdfFilePath)
        {
            StringBuilder text = new StringBuilder();

            using (PdfDocument document = PdfDocument.Open(pdfFilePath))
            {
                foreach (var page in document.GetPages())
                {
                    text.Append(page.Text);
                }
            }

            return text.ToString();
        }
    }
    //OpenAI チャット
    public class OpenAIChatClient
    {
        private readonly string _apiKey;
        private readonly RestClient _client;

        public OpenAIChatClient(string apiKey)
        {
            _apiKey = apiKey;
            _client = new RestClient("https://api.openai.com/v1/chat/completions");
        }

        public string GetChatResponse(string userMessage)
        {
            var request = new RestRequest("", Method.Post);
            request.AddHeader("Content-Type", "application/json");
            request.AddHeader("Authorization", $"Bearer {_apiKey}");

            var requestBody = new
            {
                model = "gpt-3.5-turbo", 
                messages = new[]
                {
                new { role = "user", content = userMessage }

            　　},
                max_tokens = 150
            };

            request.AddJsonBody(requestBody);

            var response = _client.Execute(request);
            var jsonResponse = JsonConvert.DeserializeObject<dynamic>(response.Content ?? "{}");

            return jsonResponse?.choices?[0]?.message?.content ?? "応答の取得に失敗しました。";
        }
    }
