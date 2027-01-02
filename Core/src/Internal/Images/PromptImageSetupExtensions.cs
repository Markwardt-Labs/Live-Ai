namespace Markwardt.LiveAi;

/// <summary>
/// What the library does with the options of an image service.
/// </summary>
internal static class PromptImageSetupExtensions
{
    private static readonly Uri openAiAddress = new("https://api.openai.com/v1");

    private static void Require(bool isMet, string message)
    {
        if (!isMet)
        {
            throw PromptException.BadSetup(message);
        }
    }

    extension(PromptImageSetup options)
    {
        /// <summary>
        /// Checks the options when they are set.
        /// </summary>
        /// <exception cref="PromptException">A value is not allowed.</exception>
        public void Validate()
        {
            switch (options)
            {
                case OpenAiImageSetup openAi:
                    Require(!string.IsNullOrWhiteSpace(openAi.ApiKey), "The image service needs an API key.");
                    Require(openAi.Models is not { } named || !new[] { named.Fast, named.Strong }.Any(model => model is not null && string.IsNullOrWhiteSpace(model)), "The name of an image model cannot be blank.");
                    Require(openAi.BaseUrl is null || (openAi.BaseUrl.IsAbsoluteUri && openAi.BaseUrl.Scheme is "http" or "https"), "The address of the image service has to start with http:// or https://.");
                    break;
                case LocalImageSetup stable:
                    Require(stable.Server is not null, "The Stable Diffusion server has no address.");
                    Require(stable.Models is { } models && !new[] { models.Fast, models.Strong }.Any(string.IsNullOrWhiteSpace), "Both capabilities need the title of a checkpoint to load.");
                    break;
                case CustomImageSetup custom:
                    Require(custom.Generator is not null, "The image generator is missing.");
                    break;
                default:
                    throw PromptException.BadSetup($"{options.GetType().Name} is not a kind of image options the library knows.");
            }
        }

        /// <summary>
        /// Lists the models of the service.
        /// </summary>
        /// <param name="cancellation">Cancels the listing.</param>
        /// <returns>The models, in the order of their names.</returns>
        /// <exception cref="PromptException">The service did not list them, or is a generator of the application's own (<see cref="PromptFailureKind.Unsupported" />).</exception>
        public async Task<IReadOnlyList<PromptImageModel>> ListModels(CancellationToken cancellation = default)
        {
            using HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };

            IReadOnlyList<PromptImageModel> models = options switch
            {
                LocalImageSetup { Server: null } => throw PromptException.BadSetup("The Stable Diffusion server has no address."),
                LocalImageSetup stable => await new StableDiffusionImageCatalog(stable.Server, http).List(cancellation),
                OpenAiImageSetup openAi when !string.IsNullOrWhiteSpace(openAi.ApiKey) => await new OpenAiImageCatalog(openAi.ApiKey, openAi.BaseUrl ?? openAiAddress, http).List(cancellation),
                OpenAiImageSetup => throw PromptException.BadSetup("The image service needs an API key."),
                CustomImageSetup => throw new PromptException(PromptFailureKind.Unsupported, "An image generator of the application's own lists no models."),
                _ => throw PromptException.BadSetup($"{options.GetType().Name} is not a kind of image options the library knows.")
            };

            if (options is not OpenAiImageSetup chosen)
            {
                return [.. models.Select(model => model with { Features = model.Features | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.Strength })];
            }

            OpenAiImageCatalog catalog = new(chosen.ApiKey, chosen.BaseUrl ?? openAiAddress, http);
            PromptImageCapability[] capabilities = [PromptImageCapability.Fast, PromptImageCapability.Strong];

            return [.. models.Select(model => model with { Features = model.Features | PromptImageFeatures.Editing | PromptImageFeatures.Mask | PromptImageFeatures.References, Automatic = [.. capabilities.Where(capability => catalog.Choose(models, capability) == model.Id)] })];
        }

        /// <summary>
        /// Makes the generator that talks to the service, by the type of the options.
        /// </summary>
        /// <returns>The generator.</returns>
        /// <exception cref="PromptException">The options are of a type the library does not know.</exception>
        public IPromptImageGenerator CreateGenerator()
            => options switch
            {
                CustomImageSetup custom => custom.Generator,
                OpenAiImageSetup openAi => new OpenAiCapabilityImageGenerator(openAi.ApiKey, openAi.Models, openAi.BaseUrl ?? openAiAddress),
                LocalImageSetup stable => new StableDiffusionImageGenerator(stable.Server, stable.Models!, 1024, 1024, [8, 20, 35], 7, null, new HttpClient(SharedHttp.Handler, false) { Timeout = TimeSpan.FromMinutes(10) }),
                _ => throw PromptException.BadSetup($"{options.GetType().Name} is not a kind of image options the library knows.")
            };
    }
}
