using TqkLibrary.Http.Streams;

namespace TestProject
{
    [TestClass]
    public class WrapperStreamTest
    {
        class CountingDisposable : IDisposable
        {
            public int Count;
            public void Dispose() => Count++;
        }

        [TestMethod]
        public void Dispose_Twice_DisposesInnerOnce()
        {
            CountingDisposable disposable = new CountingDisposable();
            WrapperStream stream = new WrapperStream(disposable, new MemoryStream());

            stream.Dispose();
            stream.Dispose();

            Assert.AreEqual(1, disposable.Count);
        }
    }
}
