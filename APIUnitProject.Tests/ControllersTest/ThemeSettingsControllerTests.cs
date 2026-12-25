using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.ThemeSettings;
using PropertyMaster.Domain.SystemSettings;
using PropertyMaster.WebApi.API.V1;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class ThemeSettingsControllerTests
    {
        private readonly Mock<IMediator> _mediator = new();
        private readonly Mock<IUserThemeRepository> _themes = new();

        private ThemeSettingsController Controller(params Claim[] claims) => new(_mediator.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) }
            }
        };

        private static Claim Id(string id) => new(ClaimTypes.NameIdentifier, id);

        [Fact]
        public async Task Get_AsksForTheSignedInUsersTheme()
        {
            _mediator.Setup(m => m.Send(new GetThemeSettingsQuery(19), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ThemeSettingsDto(UserTheme.Glass, true));

            var result = await Controller(Id("19")).Get(CancellationToken.None);

            Assert.Equal(new ThemeSettingsDto(UserTheme.Glass, true), Assert.IsType<OkObjectResult>(result.Result).Value);
        }

        [Fact]
        public async Task Get_HasNothingSaved_ForTheDemoGuestOrAnExternalSignIn()
        {
            foreach (var controller in new[] { Controller(Id("5"), new Claim(ClaimTypes.Role, "Guest")), Controller(Id("google-abc")) })
            {
                var result = await controller.Get(CancellationToken.None);
                Assert.Equal(new ThemeSettingsDto(null, false), Assert.IsType<OkObjectResult>(result.Result).Value);
            }
            _mediator.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Save_IsForTheSignedInUser()
        {
            var result = await Controller(Id("19")).Save(new SaveThemeSettingsRequest { Theme = UserTheme.Glass, DashboardTiles = true, Background = "beach" }, CancellationToken.None);

            Assert.IsType<NoContentResult>(result);
            _mediator.Verify(m => m.Send(new SaveThemeSettingsCommand(19, UserTheme.Glass, true, "beach"), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Save_WithoutAnAccount_IsRefused()
        {
            var result = await Controller(Id("google-abc")).Save(new SaveThemeSettingsRequest { Theme = UserTheme.Glass }, CancellationToken.None);

            Assert.IsType<BadRequestObjectResult>(result);
            _mediator.VerifyNoOtherCalls();
        }

        [Fact]
        public void Save_IsNotForTheDemoGuest()
            => Assert.NotNull(typeof(ThemeSettingsController).GetMethod(nameof(ThemeSettingsController.Save))!.GetCustomAttribute<NotForDemoGuestAttribute>());

        [Theory]
        [InlineData("light", true)]
        [InlineData("glass", true)]
        [InlineData("dark", false)]
        [InlineData("glass; x", false)]
        [InlineData(null, false)]
        public void OnlyKnownThemesAreAccepted(string? theme, bool valid)
        {
            var request = new SaveThemeSettingsRequest { Theme = theme! };
            Assert.Equal(valid, Validator.TryValidateObject(request, new ValidationContext(request), null, validateAllProperties: true));
        }

        [Theory]
        [InlineData("waves", true)]
        [InlineData("forest", true)]
        [InlineData("photo", true)]
        [InlineData("url(http://x)", false)]
        [InlineData("", false)]
        public void OnlyKnownBackgroundsAreAccepted(string background, bool valid)
        {
            var request = new SaveThemeSettingsRequest { Theme = UserTheme.Glass, Background = background };
            Assert.Equal(valid, Validator.TryValidateObject(request, new ValidationContext(request), null, validateAllProperties: true));
        }

        [Fact]
        public async Task Photo_IsStoredForTheUser_WithTheTypeOfItsBytes_AndANewIdEachTime()
        {
            var saved = new List<UserBackgroundPhoto>();
            _themes.Setup(t => t.SavePhotoAsync(It.IsAny<UserBackgroundPhoto>(), It.IsAny<CancellationToken>()))
                .Callback<UserBackgroundPhoto, CancellationToken>((p, _) => saved.Add(p)).Returns(Task.CompletedTask);
            var handler = new BackgroundPhotoHandlers(_themes.Object);
            var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 1 };

            var first = await handler.Handle(new SaveBackgroundPhotoCommand(19, jpeg), CancellationToken.None);
            var second = await handler.Handle(new SaveBackgroundPhotoCommand(19, jpeg), CancellationToken.None);

            Assert.NotEqual(first, second);
            Assert.All(saved, p => Assert.Equal((19, "image/jpeg"), (p.UserId, p.ContentType)));
            Assert.Equal(new[] { first, second }, saved.Select(p => p.PhotoId));
        }

        [Fact]
        public async Task Photo_ThatIsNotAPicture_OrTooLarge_IsRefused()
        {
            var tooLarge = new byte[BackgroundPhotoRules.MaxBytes + 1];
            new byte[] { 0xFF, 0xD8, 0xFF }.CopyTo(tooLarge, 0);
            var handler = new BackgroundPhotoHandlers(_themes.Object);

            foreach (var data in new[] { Array.Empty<byte>(), "<svg onload=x>"u8.ToArray(), "%PDF-1.7"u8.ToArray(), tooLarge })
                await Assert.ThrowsAsync<InputValidationException>(() => handler.Handle(new SaveBackgroundPhotoCommand(19, data), CancellationToken.None));

            _themes.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetPhoto_IsOnlyForItsOwner()
        {
            _mediator.Setup(m => m.Send(new GetBackgroundPhotoQuery(19, "p1"), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new UserBackgroundPhoto { UserId = 19, PhotoId = "p1", ContentType = "image/png", Data = new byte[] { 1 } });

            Assert.Equal("image/png", Assert.IsType<FileContentResult>(await Controller(Id("19")).GetPhoto("p1", CancellationToken.None)).ContentType);
            Assert.IsType<NotFoundResult>(await Controller(Id("20")).GetPhoto("p1", CancellationToken.None));
            Assert.IsType<NotFoundResult>(await Controller(Id("google-abc")).GetPhoto("p1", CancellationToken.None));
        }

        [Theory]
        [InlineData(nameof(ThemeSettingsController.UploadPhoto))]
        [InlineData(nameof(ThemeSettingsController.DeletePhoto))]
        public void Photo_IsNotForTheDemoGuest(string action)
            => Assert.NotNull(typeof(ThemeSettingsController).GetMethod(action)!.GetCustomAttribute<NotForDemoGuestAttribute>());

        [Fact]
        public async Task Handlers_SaveAndReadTheTheme_AndSayWhenThereIsNone()
        {
            UserTheme? saved = null;
            _themes.Setup(t => t.SaveAsync(It.IsAny<UserTheme>(), It.IsAny<CancellationToken>()))
                .Callback<UserTheme, CancellationToken>((t, _) => saved = t).Returns(Task.CompletedTask);
            _themes.Setup(t => t.GetAsync(19, It.IsAny<CancellationToken>())).ReturnsAsync(() => saved);
            var get = new GetThemeSettingsQueryHandler(_themes.Object);

            Assert.Equal(new ThemeSettingsDto(null, false), await get.Handle(new GetThemeSettingsQuery(19), CancellationToken.None));

            await new SaveThemeSettingsCommandHandler(_themes.Object)
                .Handle(new SaveThemeSettingsCommand(19, UserTheme.Glass, true, "beach"), CancellationToken.None);

            Assert.Equal(19, saved!.UserId);
            Assert.Equal(new ThemeSettingsDto(UserTheme.Glass, true, "beach"), await get.Handle(new GetThemeSettingsQuery(19), CancellationToken.None));
        }
    }
}
