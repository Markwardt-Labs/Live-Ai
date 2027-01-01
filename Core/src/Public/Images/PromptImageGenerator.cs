namespace Markwardt.LiveAi;

/// <summary>
/// Makes images: for the AI of a session, which asks for them with the <c>generate_image</c> tool, or for the application directly. <see cref="Factory" /> makes the library's own; an application gives one of its own to the AI with <see cref="CustomImageSetup" />.
/// </summary>
public interface IPromptImageGenerator
{
    /// <summary>
    /// Gets what the generator can do beyond the basics, which decides what the AI is offered.
    /// </summary>
    PromptImageFeatures Features { get; }

    /// <summary>
    /// Gets advice on how to describe an image to this generator, which is added to the description of the tool, or <see langword="null" /> for none.
    /// </summary>
    string? PromptGuide { get; }

    /// <summary>
    /// Makes images.
    /// </summary>
    /// <param name="request">What to make.</param>
    /// <param name="cancellation">Cancels the work.</param>
    /// <returns>The images, which can be fewer than asked for when the generator makes fewer. A failure, a refusal included, is thrown, and its message is what the AI reads.</returns>
    /// <exception cref="PromptException">A generator of the library could not make the image: the service could not be reached (<see cref="PromptFailureKind.Connection" />), or refused it with the kind that says why.</exception>
    Task<IReadOnlyList<PromptImageResult>> Generate(PromptImageRequest request, CancellationToken cancellation = default);

    /// <summary>
    /// Makes the generators of the library.
    /// </summary>
    public interface IFactory
    {
        /// <summary>
        /// Makes the generator that talks to an image service.
        /// </summary>
        /// <param name="setup">The service and how it is reached.</param>
        /// <returns>The generator. It contacts the service only when it makes an image.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="setup" /> is <see langword="null" />.</exception>
        /// <exception cref="PromptException">A value of the setup is not allowed (<see cref="PromptFailureKind.Configuration" />).</exception>
        IPromptImageGenerator Create(PromptImageSetup setup);
    }

    /// <inheritdoc />
    public sealed class Factory : IFactory
    {
        /// <inheritdoc />
        public IPromptImageGenerator Create(PromptImageSetup setup)
        {
            ArgumentNullException.ThrowIfNull(setup);
            setup.Validate();
            return setup.CreateGenerator();
        }
    }
}
