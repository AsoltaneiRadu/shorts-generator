using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace Arsenal.Rag;

/// <summary>bge-small-en-v1.5, local pe CPU. Vectorul este cel al primului token (CLS), cum cere modelul.</summary>
public sealed class BgeEmbedder : IEmbedder, IDisposable
{
    private const int MaxTokens = 512;
    // Prefix cerut de model doar pentru întrebări.
    private const string QueryPrefix = "Represent this sentence for searching relevant passages: ";

    private readonly InferenceSession _session;
    private readonly BertTokenizer _tokenizer;

    public BgeEmbedder(string folder)
    {
        var model = Path.Combine(folder, "model.onnx");
        if (!File.Exists(model)) throw new FileNotFoundException("Lipsește modelul de embeddings (vezi README).", model);
        _session = new InferenceSession(model);
        _tokenizer = BertTokenizer.Create(Path.Combine(folder, "vocab.txt"), new BertOptions { LowerCaseBeforeTokenization = true });
    }

    public string ModelId => "bge-small-en-v1.5@5c38ec7c";

    public float[] EmbedPassage(string text) => Embed(text);
    public float[] EmbedQuery(string text) => Embed(QueryPrefix + text);

    private float[] Embed(string text)
    {
        var ids = _tokenizer.EncodeToIds(text).Select(i => (long)i).ToArray();
        if (ids.Length > MaxTokens)
        {
            ids = ids[..MaxTokens];
            ids[^1] = _tokenizer.SeparatorTokenId;
        }
        int[] shape = [1, ids.Length];
        using var output = _session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, ids.Length).ToArray(), shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[ids.Length], shape))
        ]);
        var states = output.First().AsTensor<float>();
        var vector = new float[states.Dimensions[2]];
        for (var i = 0; i < vector.Length; i++) vector[i] = states[0, 0, i];
        return vector;
    }

    public void Dispose() => _session.Dispose();
}
