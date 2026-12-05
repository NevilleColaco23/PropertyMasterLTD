using PropertyMaster.Application.Common.Exceptions;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class InputValidationExceptionTests
    {
        [Fact]
        public void ToString_OfAThrownException_ListsTheErrors()
        {
            // Once thrown, the exception has a TargetSite, which used to make ToString (and so every log of it) crash
            InputValidationException caught;
            try
            {
                throw new InputValidationException(("Property", "Select a property first."));
            }
            catch (InputValidationException e)
            {
                caught = e;
            }

            var text = caught.ToString();

            Assert.Contains("Property", text);
            Assert.Contains("Select a property first.", text);
        }
    }
}
