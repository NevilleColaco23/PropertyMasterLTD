using AspNetCore.Identity.MongoDbCore.Models;
using MongoDbGenericRepository.Attributes;

namespace PropertyMaster.Infrastructure.Models
{
    [CollectionName("Roles")]

    public class ApplicationRoleIdentity : MongoIdentityRole<int>
    {
    }
}
