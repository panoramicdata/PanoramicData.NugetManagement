using PanoramicData.NugetManagement.Web.Services;

namespace PanoramicData.NugetManagement.Test;

/// <summary>
/// A scripted <see cref="IChatModel"/> that takes the arguments a test never reads off the subclass,
/// leaving it only the conversation to look at and the turn to answer with.
/// </summary>
internal abstract class B1ChatModelBase : IChatModel
{
	public Task<AiModelTurn> NextAsync(
		string systemPrompt,
		IReadOnlyList<AiMessage> conversation,
		IReadOnlyList<AiToolSpec> tools,
		Action<AiStreamDelta>? onDelta,
		CancellationToken cancellationToken)
	{
		FakeArguments.Accept(systemPrompt, tools, onDelta, cancellationToken);

		return NextTurn(conversation);
	}

	/// <summary>Answers one model turn.</summary>
	/// <param name="conversation">The conversation the session sent.</param>
	protected abstract Task<AiModelTurn> NextTurn(IReadOnlyList<AiMessage> conversation);
}
