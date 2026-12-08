using HtmlAgilityPack;
using Newtonsoft.Json.Linq;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using RestSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NintendoMetadata.Client
{
    internal sealed class HongKongNintendoClient : NintendoClient
    {
        private const string StoreTitleUrl = "https://ec.nintendo.com/HK/zh/titles/";
        private static readonly object aliasCatalogLock = new object();
        private static JArray aliasCatalog;
        private static DateTime aliasCatalogExpires;

        protected override string BaseUrl => "https://www.nintendo.com";

        public HongKongNintendoClient(MetadataRequestOptions options, NintendoMetadataSettings settings)
            : base(options, settings)
        {
        }

        protected override void InitRestClient()
        {
            restClient = new RestClient(new RestClientOptions(BaseUrl) { MaxTimeout = 12000 });
        }

        public override List<NintendoGame> SearchGames(string name)
        {
            var query = name?.Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                return new List<NintendoGame>();
            }

            try
            {
                var games = SearchCatalog(query, "hk");
                if (games.Count == 0 && Regex.IsMatch(query, @"[\u3400-\u9fff]"))
                {
                    games = SearchCatalog(query, "zh-hans-hk");
                }

                if (games.Count == 0)
                {
                    var localizedTitle = FindTraditionalTitle(query);
                    if (!string.IsNullOrEmpty(localizedTitle))
                    {
                        games = SearchCatalog(localizedTitle, "hk");
                    }
                }

                return games;
            }
            catch (Exception e)
            {
                logger.Error(e, "Error searching the Nintendo Hong Kong catalog.");
                return new List<NintendoGame>();
            }
        }

        private List<NintendoGame> SearchCatalog(string query, string locale)
        {
            var request = new RestRequest($"/{locale}/api/search", Method.Get)
                .AddQueryParameter("directory", "software")
                .AddQueryParameter("k", query)
                .AddQueryParameter("size", "24");
            var items = ExecuteRequest(request)["items"] as JArray;
            if (items == null)
            {
                return new List<NintendoGame>();
            }

            var key = MatchKey(query);
            return items.OfType<JObject>()
                .Where(item => !string.IsNullOrWhiteSpace((string)item["title"]))
                .Where(item => AcceptsPlatform((string)item["hardwareCategory"]))
                .Select(ParseGame)
                .OrderByDescending(game => IsExactTitle(game.Title, key))
                .ThenByDescending(game => MatchKey(game.Title).StartsWith(key, StringComparison.Ordinal))
                .Where(game => !options.IsBackgroundDownload || IsExactTitle(game.Title, key))
                .GroupBy(game => game.NSUID ?? game.Title, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }

        private bool AcceptsPlatform(string hardware)
        {
            var platform = options.GameData.Platforms?.FirstOrDefault();
            if (platform?.SpecificationId == "nintendo_switch2" || platform?.Name == "Nintendo Switch 2")
            {
                return hardware == "Nintendo Switch 2" || hardware == "Nintendo Switch 2 Edition";
            }

            if (platform?.SpecificationId == "nintendo_switch" || platform?.Name == "Nintendo Switch")
            {
                return hardware == "Nintendo Switch";
            }

            return true;
        }

        private NintendoGame ParseGame(JObject item)
        {
            var title = ((string)item["title"]).Trim();
            var hardware = (string)item["hardwareCategory"];
            var publisher = (string)item["publisher"];
            var developer = (string)item["developer"];
            var id = (string)item["nsuid"] ?? "";
            var imageUrl = (string)item.SelectToken("imageHero.url");
            var game = new NintendoGame
            {
                Name = title,
                Title = title,
                NSUID = Regex.IsMatch(id, @"^[0-9]{14}$") ? id : null,
                Image = CatalogImage(imageUrl, "w=640&fm=jpg"),
                LandscapeImage = CatalogImage(imageUrl, "fm=jpg")
            };
            game.WideCoverImage = game.Image;

            const DateTimeStyles dateStyles = DateTimeStyles.RoundtripKind;
            if (DateTime.TryParse((string)item["releaseDateDownload"], CultureInfo.InvariantCulture, dateStyles, out var date)
                || DateTime.TryParse((string)item["releaseDate"], CultureInfo.InvariantCulture, dateStyles, out date))
            {
                game.ReleaseDate = new ReleaseDate(date.Date);
            }

            var dateLabel = game.ReleaseDate.HasValue ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            game.Description = string.Join(" | ", new[] { hardware, dateLabel, publisher }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            if (!string.IsNullOrWhiteSpace(publisher))
            {
                game.Publishers.Add(new MetadataNameProperty(publisher.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(developer))
            {
                game.Developers.Add(new MetadataNameProperty(developer.Trim()));
            }

            if (game.NSUID != null)
            {
                game.Links.Add(new Link("Nintendo eShop (Hong Kong)", StoreTitleUrl + game.NSUID));
            }
            else if (Uri.TryCreate(new Uri(BaseUrl), (string)item["pageLinkCustom"], out var link)
                && link.AbsolutePath != "/" && link.Scheme == Uri.UriSchemeHttps)
            {
                game.Links.Add(new Link("Nintendo Hong Kong", link.AbsoluteUri));
            }

            return game;
        }

        public override NintendoGame GetGameDetails(NintendoGame game)
        {
            if (game.NSUID == null)
            {
                return game;
            }

            try
            {
                var page = new HtmlDocument();
                page.LoadHtml(Download(new RestRequest(new Uri(StoreTitleUrl + game.NSUID), Method.Get)));
                var root = page.DocumentNode;
                var title = ReadText(root.SelectSingleNode("//meta[@name='search.name']")?.GetAttributeValue("content", ""));
                if (string.IsNullOrEmpty(title))
                {
                    return game;
                }

                game.Title = title;
                var description = ReadText(root.SelectSingleNode("//*[@aria-label='Product description']//p")?.InnerText)
                    ?? ReadText(root.SelectSingleNode("//meta[@name='description']")?.GetAttributeValue("content", ""));
                if (description != null)
                {
                    game.FullDescription = Regex.Replace(WebUtility.HtmlEncode(description), @"\r\n?|\n", "<br>");
                }

                var genreText = ReadText(root.SelectSingleNode("//div[normalize-space(text())='類型']/following-sibling::div[1]")?.InnerText);
                if (genreText != null)
                {
                    game.Genres = genreText.Split('/').Select(genre => genre.Trim())
                        .Where(genre => genre.Length > 0)
                        .Select(genre => (MetadataProperty)new MetadataNameProperty(genre))
                        .ToList();
                }

                var imageUrl = root.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", "");
                var hero = CatalogImage(imageUrl, "");
                game.LandscapeImage = hero ?? game.LandscapeImage;
                game.Image = game.Image ?? hero;
                game.WideCoverImage = game.WideCoverImage ?? hero;
            }
            catch (Exception e)
            {
                logger.Error(e, "Error retrieving Nintendo Hong Kong product details.");
            }

            return game;
        }

        private string FindTraditionalTitle(string query)
        {
            var key = MatchKey(query);
            if (key.Length == 0)
            {
                return null;
            }

            JArray catalog;
            lock (aliasCatalogLock)
            {
                if (aliasCatalog == null || DateTime.UtcNow >= aliasCatalogExpires)
                {
                    aliasCatalog = JArray.Parse(Download(new RestRequest("/hk/data/json/switch_software.json", Method.Get)));
                    aliasCatalogExpires = DateTime.UtcNow.AddHours(4);
                }

                catalog = aliasCatalog;
            }

            // The legacy Hong Kong list retains alternate titles and older English page slugs.
            return catalog.OfType<JObject>()
                .Where(item => string.IsNullOrEmpty((string)item["only_for"]) || (string)item["only_for"] == "hk")
                .FirstOrDefault(item => MatchKey((string)item["title_sc"]) == key || MatchesEnglishSlug(item, key))
                ?.Value<string>("title");
        }

        private string Download(RestRequest request)
        {
            var response = restClient.Execute(request);
            if (!response.IsSuccessful || string.IsNullOrWhiteSpace(response.Content))
            {
                throw new InvalidOperationException($"Nintendo returned HTTP {(int)response.StatusCode}.", response.ErrorException);
            }

            return response.Content;
        }

        private static bool MatchesEnglishSlug(JObject item, string key)
        {
            var path = ((string)item["link"] ?? "").TrimEnd('/');
            var slug = path.Substring(path.LastIndexOf('/') + 1);
            return slug.IndexOfAny(new[] { '-', '_' }) >= 0 && MatchKey(slug) == key;
        }

        private static bool IsExactTitle(string title, string key)
        {
            return MatchKey(title) == key || Regex.Matches(title, @"[（(]([^（）()]+)[）)]")
                .Cast<Match>().Any(match => MatchKey(match.Groups[1].Value) == key);
        }

        private static string MatchKey(string value)
        {
            return string.Concat((value ?? "").Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit))
                .ToLowerInvariant();
        }

        private static string ReadText(string value)
        {
            var text = HtmlEntity.DeEntitize(value ?? "").Trim();
            return text.Length > 0 ? text : null;
        }

        private static MetadataFile CatalogImage(string value, string contentfulQuery)
        {
            if (Uri.TryCreate(HtmlEntity.DeEntitize(value ?? ""), UriKind.Absolute, out var image)
                && image.Scheme == Uri.UriSchemeHttps)
            {
                if (image.Host == "images.ctfassets.net" && contentfulQuery.Length > 0)
                {
                    image = new UriBuilder(image) { Query = contentfulQuery }.Uri;
                }

                return new MetadataFile(image.AbsoluteUri);
            }

            return null;
        }
    }
}
