using MongoDB.Bson;
using Moq;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Common.MenuPermissions;

namespace APIUnitProject.Tests.ApplicationTests.MenuPermissions
{
    public class GetMenuPermissionsQueryHandlerTests
    {
        [Fact]
        public async Task Handle_FiltersByUserInDatabase_AndSkipsNonNumericIds()
        {
            INamedQuery? captured = null;
            var repo = new Mock<IMenuPermissionRepository>();
            repo.Setup(r => r.GetListBy<GetMenuPermissionDTO>(MongoCollections.MenuPermissionsCollection, It.IsAny<INamedQuery>()))
                .Callback<string, INamedQuery>((_, q) => captured = q)
                .Returns(new List<GetMenuPermissionDTO> { new() { Id = 7, UserId = 3, MenuId = 9 } });
            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(u => u.MenuPermissions).Returns(repo.Object);

            var result = await new GetMenuPermissionsQueryHandler(unitOfWork.Object)
                .Handle(new GetMenuPermissionsQuery { UserId = 3 }, CancellationToken.None);

            Assert.Single(result.Results);
            Assert.NotNull(captured?.BsonPipeline);
            var match = captured!.BsonPipeline![0].AsBsonDocument["$match"].AsBsonDocument;
            Assert.Equal(new BsonDocument("$type", "number"), match["_id"]);
            Assert.Equal(3, match["UserId"].AsInt32);
            Assert.False(match.Contains("MenuID"));
        }
    }
}
